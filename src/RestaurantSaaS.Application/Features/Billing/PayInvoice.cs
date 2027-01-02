using FluentValidation;
using Microsoft.EntityFrameworkCore;
using RestaurantSaaS.Application.Abstractions;
using RestaurantSaaS.Application.Common.Exceptions;
using RestaurantSaaS.Application.Features.Audit;
using RestaurantSaaS.Application.Features.Cash;
using RestaurantSaaS.Application.Features.Orders;
using RestaurantSaaS.Application.Features.Settings;
using RestaurantSaaS.Application.Features.Tables;
using RestaurantSaaS.Application.Messaging;
using RestaurantSaaS.Application.Security;
using RestaurantSaaS.Contracts.Dtos;
using RestaurantSaaS.Domain.Entities;
using RestaurantSaaS.Domain.Enums;
using RestaurantSaaS.Domain.Security;

namespace RestaurantSaaS.Application.Features.Billing;

// FR-M11-03 and FR-M11-04: payment of an invoice with one or more methods, change, and closing the order.
//
// Rules (M11 assumptions):
// - Cash can be more than the amount due: the difference is the change. Card, online and other non-cash methods can
//   never be more than what is still due.
// - Less than the amount due is allowed: the invoice becomes PartiallyPaid and the rest can be paid later.
// - Customer credit (Udhaar) is not offered before M21, and is refused here.
// - When the last invoice of the order is paid, the order is Completed and its tables become Free.

[RequirePermission(Permissions.PaymentTake)]
[RequireActiveLicense]
public sealed record PayInvoiceCommand(PayInvoiceRequest Request) : IRequest<PayInvoiceResultDto>;

internal sealed class PayInvoiceValidator : AbstractValidator<PayInvoiceCommand>
{
    public PayInvoiceValidator()
    {
        RuleFor(x => x.Request.InvoiceId).NotEmpty();
        RuleFor(x => x.Request.ClientRequestId).NotEmpty();

        RuleFor(x => x.Request.Lines)
            .Must(l => l is { Count: > 0 and <= 6 })
            .WithMessage("Enter at least one payment.")
            .Must(l => l is null || l.Select(x => x.PaymentMethodId).Distinct().Count() == l.Count)
            .WithMessage("Use each payment method once.");

        RuleForEach(x => x.Request.Lines).ChildRules(line =>
        {
            line.RuleFor(l => l.PaymentMethodId).NotEmpty();
            line.RuleFor(l => l.Amount).GreaterThan(0m).WithMessage("Enter an amount more than zero.").LessThan(1_000_000_000m);
            line.RuleFor(l => l.ReferenceNo).MaximumLength(100);
        });
    }
}

internal sealed class PayInvoiceHandler(
    IApplicationDbContext db,
    ICurrentUser current,
    IClock clock,
    NumberSequenceService numbers,
    TableStatusService tableStatus,
    AuditTrail audit) : IRequestHandler<PayInvoiceCommand, PayInvoiceResultDto>
{
    public async Task<PayInvoiceResultDto> HandleAsync(PayInvoiceCommand command, CancellationToken ct)
    {
        var request = command.Request;
        var userId = current.UserId ?? throw new UnauthorizedException("unauthenticated", "Please sign in to continue.");
        var now = clock.UtcNow;

        // The same request again (a double tap, a retry): show what was done, take nothing twice.
        var done = await db.Set<Payment>().AsNoTracking()
            .FirstOrDefaultAsync(p => p.ClientRequestId == request.ClientRequestId, ct);

        if (done is not null)
        {
            return await AlreadyDoneAsync(done, ct);
        }

        var invoice = await db.Set<Invoice>().FirstOrDefaultAsync(i => i.Id == request.InvoiceId, ct)
            ?? throw BillingRules.InvoiceNotFound();

        if (invoice.Status is not (InvoiceStatus.Open or InvoiceStatus.PartiallyPaid) || invoice.OrderId is not { } orderId)
        {
            throw new RequestRejectedException("invoice_closed", "This invoice cannot take a payment.");
        }

        var order = await db.Set<Order>().FirstOrDefaultAsync(o => o.Id == orderId, ct)
            ?? throw OrderRules.NotFound();

        BillingRules.RequireBillable(order);

        var places = await BillingRules.PlacesAsync(db, order.TenantId, ct);

        if (request.Lines.Any(l => Math.Round(l.Amount, places) != l.Amount))
        {
            throw new RequestRejectedException("amount_invalid", "The amount has too many decimal places.");
        }

        var methodIds = request.Lines.Select(l => l.PaymentMethodId).ToList();

        var methods = await db.Set<PaymentMethod>().AsNoTracking()
            .Where(m => methodIds.Contains(m.Id) && m.IsActive)
            .ToDictionaryAsync(m => m.Id, ct);

        if (methods.Count != methodIds.Count)
        {
            throw new RequestRejectedException("method_not_found", "A payment method is not available.");
        }

        foreach (var line in request.Lines)
        {
            var method = methods[line.PaymentMethodId];

            if (method.MethodType == PaymentMethodMethodType.Credit)
            {
                throw new RequestRejectedException("credit_not_available", "Credit sales are not available yet.");
            }

            if (method.RequiresReference && string.IsNullOrWhiteSpace(line.ReferenceNo))
            {
                throw new RequestRejectedException("reference_required", $"Enter the reference number for {method.Name}.");
            }
        }

        // M15: with shifts on, money goes into the cashier's open shift. Without one it opens here with 0 cash.
        Shift? shift = null;

        if (await CashRules.UsesShiftsAsync(db, order.TenantId, ct))
        {
            shift = await CashRules.OpenShiftOfAsync(db, order.BranchId, userId, ct)
                ?? await CashRules.AddShiftAsync(
                    db, numbers, audit, order.TenantId, order.BranchId, userId, now, 0m, null, "Opened by the first payment", ct);
        }

        var due = invoice.BalanceAmount;
        var nonCash = request.Lines.Where(l => methods[l.PaymentMethodId].MethodType != PaymentMethodMethodType.Cash).Sum(l => l.Amount);

        if (nonCash > due)
        {
            throw new RequestRejectedException("overpaid", "Card and other non-cash payments cannot be more than the amount due.");
        }

        // Cash fills what is left; anything above that is change.
        var cashRoom = due - nonCash;
        var applied = 0m;
        var change = 0m;
        var rows = new List<Payment>();

        foreach (var line in request.Lines)
        {
            var method = methods[line.PaymentMethodId];
            var isCash = method.MethodType == PaymentMethodMethodType.Cash;
            var amount = isCash ? Math.Min(line.Amount, cashRoom) : line.Amount;

            if (amount <= 0m)
            {
                throw new RequestRejectedException("payment_not_needed", $"{method.Name} is not needed: the amount due is already covered.");
            }

            if (isCash)
            {
                cashRoom -= amount;
            }

            var lineChange = isCash ? line.Amount - amount : 0m;
            applied += amount;
            change += lineChange;

            rows.Add(new Payment
            {
                TenantId = order.TenantId,
                BranchId = order.BranchId,
                PaymentNumber = await numbers.NextAsync(order.BranchId, DocumentKinds.Payment, ct),
                ClientRequestId = rows.Count == 0 ? request.ClientRequestId : null,
                PaymentType = PaymentPaymentType.Sale,
                InvoiceId = invoice.Id,
                OrderId = order.Id,
                CustomerId = invoice.CustomerId,
                PaymentMethodId = method.Id,
                Amount = amount,
                TenderedAmount = isCash ? line.Amount : null,
                ChangeAmount = isCash ? lineChange : null,
                TipAmount = 0m,
                ReferenceNo = string.IsNullOrWhiteSpace(line.ReferenceNo) ? null : line.ReferenceNo.Trim(),
                Status = PaymentStatus.Completed,
                PaidAt = now,
                ReceivedBy = userId,
                ShiftId = shift?.Id,
            });
        }

        foreach (var row in rows)
        {
            db.Set<Payment>().Add(row);
        }

        var cashTaken = rows.Where(r => methods[r.PaymentMethodId].MethodType == PaymentMethodMethodType.Cash).Sum(r => r.Amount);

        if (shift is not null)
        {
            // Changing the shift row makes a shift close at the same moment fail and retry.
            shift.TotalSales += applied;
            shift.ExpectedCash += cashTaken;

            if (cashTaken > 0m)
            {
                CashRules.LogDrawer(db, shift, userId, now, CashDrawerReason.Sale);
            }
        }

        invoice.PaidAmount += applied;
        invoice.BalanceAmount = invoice.TotalAmount - invoice.PaidAmount;
        invoice.Status = invoice.BalanceAmount <= 0m ? InvoiceStatus.Paid : InvoiceStatus.PartiallyPaid;

        order.PaidAmount += applied;
        order.BalanceAmount = order.TotalAmount - order.PaidAmount;
        order.PaymentStatus = order.BalanceAmount <= 0m ? OrderPaymentStatus.Paid : OrderPaymentStatus.Partial;

        var completed = false;

        if (order.BalanceAmount <= 0m)
        {
            var from = order.Status.ToString();
            order.Status = OrderStatus.Completed;
            order.CompletedAt = now;
            order.CashierId = userId;
            OrderRules.AddHistory(db, order, from, OrderStatus.Completed, userId, now, "Paid");

            var tableIds = await db.Set<OrderTable>().AsNoTracking()
                .Where(t => t.OrderId == order.Id)
                .Select(t => t.TableId)
                .ToListAsync(ct);

            foreach (var tableId in tableIds)
            {
                await tableStatus.ReleaseAsync(tableId, order.Id, ct);
            }

            completed = true;
        }

        audit.Add(
            "payment.taken",
            "Invoice",
            invoice.Id,
            newValues: new
            {
                invoice.InvoiceNumber,
                order.OrderNumber,
                Applied = applied,
                Change = change,
                Methods = rows.Select(r => new { Method = methods[r.PaymentMethodId].Name, r.Amount }).ToList(),
                OrderCompleted = completed,
            },
            branchId: order.BranchId);

        if (await OrderLoader.TrySaveAsync(db, ct) is not null)
        {
            throw OrderRules.Changed();
        }

        return new PayInvoiceResultDto(await BillReader.ReadAsync(db, order.Id, ct), invoice.Id, applied, change, completed);
    }

    private async Task<PayInvoiceResultDto> AlreadyDoneAsync(Payment first, CancellationToken ct)
    {
        var invoiceId = first.InvoiceId ?? throw BillingRules.InvoiceNotFound();
        var orderId = first.OrderId ?? throw OrderRules.NotFound();

        var same = await db.Set<Payment>().AsNoTracking()
            .Where(p => p.InvoiceId == invoiceId && p.PaidAt == first.PaidAt)
            .ToListAsync(ct);

        var bill = await BillReader.ReadAsync(db, orderId, ct);

        return new PayInvoiceResultDto(
            bill, invoiceId, same.Sum(p => p.Amount), same.Sum(p => p.ChangeAmount ?? 0m), bill.OrderStatus == nameof(OrderStatus.Completed));
    }
}

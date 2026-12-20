using FluentValidation;
using Microsoft.EntityFrameworkCore;
using RestaurantSaaS.Application.Abstractions;
using RestaurantSaaS.Application.Common.Exceptions;
using RestaurantSaaS.Application.Features.Audit;
using RestaurantSaaS.Application.Features.Orders;
using RestaurantSaaS.Application.Features.Settings;
using RestaurantSaaS.Application.Messaging;
using RestaurantSaaS.Application.Security;
using RestaurantSaaS.Contracts.Dtos;
using RestaurantSaaS.Domain.Entities;
using RestaurantSaaS.Domain.Enums;
using RestaurantSaaS.Domain.Security;

namespace RestaurantSaaS.Application.Features.Billing;

// FR-M11-02: the invoices of an order. One invoice for everything, one per group of lines, or equal parts.
// An invoice starts Open (nothing paid). Paying is a separate step (PayInvoiceCommand).

[RequirePermission(Permissions.PaymentTake)]
[RequireActiveLicense]
public sealed record CreateInvoicesCommand(CreateInvoicesRequest Request) : IRequest<BillDto>;

internal sealed class CreateInvoicesValidator : AbstractValidator<CreateInvoicesCommand>
{
    public CreateInvoicesValidator()
    {
        RuleFor(x => x.Request.OrderId).NotEmpty();
        RuleFor(x => x.Request.ClientRequestId).NotEmpty();
        RuleFor(x => x.Request.Mode).Must(m => m is "Items" or "Equal").WithMessage("Choose how to split the bill.");

        When(x => x.Request.Mode == "Items", () =>
            RuleFor(x => x.Request.OrderItemIds)
                .Must(ids => ids is { Count: > 0 and <= 200 })
                .WithMessage("Choose at least one item."));

        When(x => x.Request.Mode == "Equal", () =>
            RuleFor(x => x.Request.Parts)
                .Must(p => p is >= 2 and <= BillingRules.MaxParts)
                .WithMessage($"Choose 2 to {BillingRules.MaxParts} parts."));
    }
}

internal sealed class CreateInvoicesHandler(
    IApplicationDbContext db,
    ICurrentUser current,
    IClock clock,
    NumberSequenceService numbers,
    InvoiceMath math,
    AuditTrail audit) : IRequestHandler<CreateInvoicesCommand, BillDto>
{
    public async Task<BillDto> HandleAsync(CreateInvoicesCommand command, CancellationToken ct)
    {
        var request = command.Request;
        var userId = current.UserId ?? throw new UnauthorizedException("unauthenticated", "Please sign in to continue.");
        var now = clock.UtcNow;

        // The same request again (a double tap, a retry): nothing new is made.
        if (await db.Set<Invoice>().AnyAsync(i => i.ClientRequestId == request.ClientRequestId, ct))
        {
            return await BillReader.ReadAsync(db, request.OrderId, ct);
        }

        var order = await db.Set<Order>().FirstOrDefaultAsync(o => o.Id == request.OrderId, ct)
            ?? throw OrderRules.NotFound();

        BillingRules.RequireBillable(order);

        var lines = await db.Set<OrderItem>().AsNoTracking()
            .Where(i => i.OrderId == order.Id && !i.IsVoided)
            .OrderBy(i => i.SortOrder).ThenBy(i => i.Id)
            .ToListAsync(ct);

        if (lines.Count == 0)
        {
            throw new RequestRejectedException("order_empty", "The order has no items to bill.");
        }

        if (order.TotalAmount <= 0m)
        {
            throw new RequestRejectedException("zero_total", "A bill with a zero total cannot be paid here.");
        }

        var existing = await db.Set<Invoice>().AsNoTracking()
            .Where(i => i.OrderId == order.Id && i.Status != InvoiceStatus.Void)
            .ToListAsync(ct);

        var existingIds = existing.Select(i => i.Id).ToList();

        var existingItems = await db.Set<InvoiceItem>().AsNoTracking()
            .Where(i => existingIds.Contains(i.InvoiceId))
            .ToListAsync(ct);

        var existingTaxes = await db.Set<InvoiceTax>().AsNoTracking()
            .Where(t => existingIds.Contains(t.InvoiceId))
            .ToListAsync(ct);

        // Earlier invoices as portions, to give the last invoice what is left.
        var previous = existing.Select(i =>
        {
            var taxes = existingTaxes.Where(t => t.InvoiceId == i.Id).ToList();

            return new Portion(
                i.SubTotal, i.DiscountAmount, i.ServiceCharge, i.TaxAmount, i.RoundOff, i.TotalAmount,
                taxes.Select(t => t.TaxableAmount).DefaultIfEmpty(0m).Max(),
                taxes.Select(t => new TaxPart(t.TaxName, t.Rate, t.TaxAmount, false)).ToList());
        }).ToList();

        var ctx = await math.LoadAsync(order, lines, ct);
        var created = new List<Invoice>();

        if (request.Mode == "Items")
        {
            if (existing.Any(BillingRules.IsEqual))
            {
                throw new RequestRejectedException("split_mixed", "This bill is split in equal parts. Cancel the unpaid parts to split it by items.");
            }

            var billed = existingItems.Where(i => i.OrderItemId.HasValue).Select(i => i.OrderItemId!.Value).ToHashSet();
            var remaining = lines.Where(l => !billed.Contains(l.Id)).ToList();
            var wanted = request.OrderItemIds!.Distinct().ToHashSet();
            var chosen = remaining.Where(l => wanted.Contains(l.Id)).ToList();

            if (chosen.Count == 0 || chosen.Count != wanted.Count)
            {
                throw new RequestRejectedException("lines_not_available", "Some of these items are already on an invoice. Reload the bill.");
            }

            var isLast = chosen.Count == remaining.Count;
            var portion = isLast ? math.Remainder(ctx, previous) : await math.ForItemsAsync(ctx, chosen, ct);
            var label = existing.Count == 0 && isLast ? null : $"Bill {existing.Count + 1}";

            var invoice = await BuildAsync(order, portion, label, request.ClientRequestId, userId, now, ctx, ct);

            foreach (var line in chosen)
            {
                db.Set<InvoiceItem>().Add(new InvoiceItem
                {
                    TenantId = order.TenantId,
                    BranchId = order.BranchId,
                    InvoiceId = invoice.Id,
                    OrderItemId = line.Id,
                    ItemName = line.ItemName,
                    VariantName = line.VariantName,
                    Quantity = line.Quantity,
                    UnitPrice = line.UnitPrice,
                    DiscountAmount = line.DiscountAmount,
                    LineTotal = line.LineTotal,
                });
            }

            created.Add(invoice);
        }
        else
        {
            if (existing.Count > 0)
            {
                throw new RequestRejectedException("split_mixed", "This order already has an invoice. Cancel the unpaid invoices to split it in equal parts.");
            }

            var n = request.Parts!.Value;
            var portions = math.EqualParts(ctx, n);

            for (var i = 0; i < n; i++)
            {
                var portion = portions[i];

                var invoice = await BuildAsync(
                    order, portion, $"{BillingRules.EqualLabelPrefix}{i + 1} of {n}",
                    i == 0 ? request.ClientRequestId : null, userId, now, ctx, ct);

                db.Set<InvoiceItem>().Add(new InvoiceItem
                {
                    TenantId = order.TenantId,
                    BranchId = order.BranchId,
                    InvoiceId = invoice.Id,
                    OrderItemId = null,
                    ItemName = $"{order.OrderNumber} - share {i + 1} of {n}",
                    Quantity = 1m,
                    UnitPrice = portion.SubTotal,
                    DiscountAmount = portion.Discount,
                    LineTotal = portion.SubTotal - portion.Discount,
                });

                created.Add(invoice);
            }
        }

        foreach (var invoice in created)
        {
            audit.Add(
                "invoice.created",
                "Invoice",
                invoice.Id,
                newValues: new { invoice.InvoiceNumber, order.OrderNumber, invoice.SplitLabel, invoice.TotalAmount },
                branchId: order.BranchId);
        }

        if (await OrderLoader.TrySaveAsync(db, ct) is not null)
        {
            throw OrderRules.Changed();
        }

        return await BillReader.ReadAsync(db, order.Id, ct);
    }

    private async Task<Invoice> BuildAsync(
        Order order, Portion portion, string? label, Guid? clientRequestId, Guid userId, DateTime now, BillContext ctx, CancellationToken ct)
    {
        var invoice = new Invoice
        {
            TenantId = order.TenantId,
            BranchId = order.BranchId,
            InvoiceNumber = await numbers.NextAsync(order.BranchId, DocumentKinds.Invoice, ct),
            ClientRequestId = clientRequestId,
            InvoiceType = InvoiceInvoiceType.Sale,
            OrderId = order.Id,
            CustomerId = order.CustomerId,
            BusinessDate = order.BusinessDate,
            Status = InvoiceStatus.Open,
            SplitLabel = label,
            SubTotal = portion.SubTotal,
            DiscountAmount = portion.Discount,
            TaxAmount = portion.Tax,
            ServiceCharge = portion.Service,
            DeliveryCharge = 0m,
            RoundOff = portion.RoundOff,
            TotalAmount = portion.Total,
            PaidAmount = 0m,
            BalanceAmount = portion.Total,
            CashierId = userId,
            IssuedAt = now,
            CurrencyCode = await db.Tenants.AsNoTracking().Where(t => t.Id == order.TenantId).Select(t => t.CurrencyCode).FirstAsync(ct),
        };

        db.Set<Invoice>().Add(invoice);

        foreach (var tax in portion.Taxes)
        {
            db.Set<InvoiceTax>().Add(new InvoiceTax
            {
                TenantId = order.TenantId,
                BranchId = order.BranchId,
                InvoiceId = invoice.Id,
                TaxRateId = ctx.TaxRateIds.TryGetValue(tax.Name, out var id) ? id : null,
                TaxName = tax.Name,
                Rate = tax.Rate,
                TaxableAmount = portion.Taxable,
                TaxAmount = tax.Amount,
            });
        }

        return invoice;
    }
}

/// <summary>An invoice with no payment can be cancelled, so its lines can be billed again.</summary>
[RequirePermission(Permissions.PaymentTake)]
[RequireActiveLicense]
public sealed record CancelInvoiceCommand(Guid InvoiceId) : IRequest<BillDto>;

internal sealed class CancelInvoiceHandler(IApplicationDbContext db, AuditTrail audit)
    : IRequestHandler<CancelInvoiceCommand, BillDto>
{
    public async Task<BillDto> HandleAsync(CancelInvoiceCommand request, CancellationToken ct)
    {
        var invoice = await db.Set<Invoice>().FirstOrDefaultAsync(i => i.Id == request.InvoiceId, ct)
            ?? throw BillingRules.InvoiceNotFound();

        if (invoice.OrderId is not { } orderId)
        {
            throw BillingRules.InvoiceNotFound();
        }

        // The parts of an equal split belong together: they are cancelled together, and only while none is paid.
        List<Invoice> group = BillingRules.IsEqual(invoice)
            ? await db.Set<Invoice>()
                .Where(i => i.OrderId == orderId && i.Status != InvoiceStatus.Void && i.SplitLabel != null
                    && i.SplitLabel.StartsWith(BillingRules.EqualLabelPrefix))
                .ToListAsync(ct)
            : [invoice];

        var ids = group.Select(i => i.Id).ToList();
        var hasPayments = await db.Set<Payment>().AnyAsync(p => p.InvoiceId != null && ids.Contains(p.InvoiceId.Value), ct);

        if (group.Any(i => i.Status != InvoiceStatus.Open || i.PaidAmount > 0m) || hasPayments)
        {
            throw new RequestRejectedException("invoice_has_payments", "An invoice with a payment cannot be cancelled. Use a return instead.");
        }

        foreach (var item in group)
        {
            item.Status = InvoiceStatus.Void;
            item.BalanceAmount = 0m;
        }

        audit.Add("invoice.cancelled", "Invoice", invoice.Id, newValues: new { invoice.InvoiceNumber, Count = group.Count }, branchId: invoice.BranchId);

        if (await OrderLoader.TrySaveAsync(db, ct) is not null)
        {
            throw OrderRules.Changed();
        }

        return await BillReader.ReadAsync(db, orderId, ct);
    }
}

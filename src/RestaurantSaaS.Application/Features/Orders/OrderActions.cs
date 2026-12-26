using FluentValidation;
using Microsoft.EntityFrameworkCore;
using RestaurantSaaS.Application.Abstractions;
using RestaurantSaaS.Application.Common.Exceptions;
using RestaurantSaaS.Application.Features.Audit;
using RestaurantSaaS.Application.Features.Notifications;
using RestaurantSaaS.Application.Features.Settings;
using RestaurantSaaS.Application.Features.Tables;
using RestaurantSaaS.Application.Messaging;
using RestaurantSaaS.Application.Security;
using RestaurantSaaS.Contracts.Dtos;
using RestaurantSaaS.Domain.Entities;
using RestaurantSaaS.Domain.Enums;
using RestaurantSaaS.Domain.Security;

namespace RestaurantSaaS.Application.Features.Orders;

// Actions on a running order: send to kitchen (FR-M09-05), hold and resume (FR-M09-04),
// discount (FR-M09-06) and void or cancel (FR-M09-07).

internal static class OrderLoader
{
    /// <summary>Loads an order for a change. Closed orders are refused.</summary>
    public static async Task<Order> LoadOpenAsync(IApplicationDbContext db, Guid orderId, CancellationToken ct)
    {
        var order = await db.Set<Order>().FirstOrDefaultAsync(o => o.Id == orderId, ct)
            ?? throw OrderRules.NotFound();

        if (order.Status is OrderStatus.Completed or OrderStatus.Cancelled)
        {
            throw new RequestRejectedException("order_closed", "This order is already closed.");
        }

        await RequireNotBilledAsync(db, order.Id, ct);

        return order;
    }

    /// <summary>M11: once an invoice exists the order is fixed. Cancel the unpaid invoices first, or use a return.</summary>
    public static async Task RequireNotBilledAsync(IApplicationDbContext db, Guid orderId, CancellationToken ct)
    {
        if (await db.Set<Invoice>().AnyAsync(i => i.OrderId == orderId && i.Status != InvoiceStatus.Void, ct))
        {
            throw new RequestRejectedException(
                "order_billed", "This order is already billed. Cancel its unpaid invoices first to change it.");
        }
    }

    public static void RequireEditable(Order order)
    {
        if (order.Status == OrderStatus.Held)
        {
            throw new RequestRejectedException("order_held", "This order is on hold. Resume it first.");
        }

        if (order.Status == OrderStatus.PendingApproval)
        {
            throw new RequestRejectedException("order_closed", "This order is waiting for approval and cannot be changed.");
        }
    }

    public static Task<DbUpdateConcurrencyException?> TrySaveAsync(IApplicationDbContext db, CancellationToken ct) =>
        TrySaveCoreAsync(db, ct);

    private static async Task<DbUpdateConcurrencyException?> TrySaveCoreAsync(IApplicationDbContext db, CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
            return null;
        }
        catch (DbUpdateConcurrencyException ex)
        {
            return ex;
        }
    }
}

// ----- Send to kitchen -----

/// <summary>
/// Only the lines that were not sent yet go to the kitchen, as one new kitchen ticket (KOT). Printing is M10 and the
/// kitchen screen is M14; they read the ticket. Splitting a ticket by station comes with station routing (M16).
/// </summary>
[RequirePermission(Permissions.OrderCreate)]
[RequireActiveLicense]
public sealed record SendToKitchenCommand(Guid OrderId) : IRequest<SendToKitchenResultDto>;

internal sealed class SendToKitchenHandler(
    IApplicationDbContext db,
    ICurrentUser current,
    IClock clock,
    NumberSequenceService numbers,
    AuditTrail audit,
    NotificationPublisher notifications) : IRequestHandler<SendToKitchenCommand, SendToKitchenResultDto>
{
    public async Task<SendToKitchenResultDto> HandleAsync(SendToKitchenCommand request, CancellationToken ct)
    {
        var userId = current.UserId ?? throw new UnauthorizedException("unauthenticated", "Please sign in to continue.");
        var now = clock.UtcNow;

        var order = await OrderLoader.LoadOpenAsync(db, request.OrderId, ct);
        OrderLoader.RequireEditable(order);

        var fresh = await db.Set<OrderItem>()
            .Where(i => i.OrderId == order.Id && i.Status == OrderItemStatus.New && !i.IsVoided)
            .OrderBy(i => i.SortOrder).ThenBy(i => i.Id)
            .ToListAsync(ct);

        if (fresh.Count == 0)
        {
            throw new RequestRejectedException("nothing_to_send", "There is nothing new to send to the kitchen.");
        }

        var ids = fresh.Select(i => i.Id).ToList();
        var menuIds = fresh.Where(i => i.MenuItemId.HasValue).Select(i => i.MenuItemId!.Value).Distinct().ToList();

        var kitchenNames = menuIds.Count == 0
            ? new Dictionary<Guid, string?>()
            : await db.Set<MenuItem>().AsNoTracking()
                .Where(m => menuIds.Contains(m.Id))
                .ToDictionaryAsync(m => m.Id, m => m.KitchenName, ct);

        var modifiers = await db.Set<OrderItemModifier>().AsNoTracking()
            .Where(m => ids.Contains(m.OrderItemId))
            .OrderBy(m => m.CreatedAt).ThenBy(m => m.Id)
            .Select(m => new { m.OrderItemId, m.ModifierName, m.Quantity })
            .ToListAsync(ct);

        var tableNames = await db.Set<OrderTable>().AsNoTracking()
            .Where(t => t.OrderId == order.Id)
            .Select(t => t.Table.TableNumber)
            .ToListAsync(ct);

        var ticket = new KitchenTicket
        {
            TenantId = order.TenantId,
            BranchId = order.BranchId,
            TicketNumber = await numbers.NextAsync(order.BranchId, DocumentKinds.Ticket, ct),
            OrderId = order.Id,
            Status = KitchenTicketStatus.New,
            Priority = order.Priority,
            TableName = tableNames.Count == 0 ? null : string.Join(", ", tableNames.OrderBy(n => n, StringComparer.OrdinalIgnoreCase)),
            WaiterId = order.WaiterId,
            SentAt = now,
        };

        db.Set<KitchenTicket>().Add(ticket);

        foreach (var line in fresh)
        {
            var text = string.Join(", ", modifiers.Where(m => m.OrderItemId == line.Id)
                .Select(m => m.Quantity > 1 ? $"{m.ModifierName} x{m.Quantity}" : m.ModifierName));

            var kitchenName = line.MenuItemId is { } menuId ? kitchenNames.GetValueOrDefault(menuId) : null;

            db.Set<KitchenTicketItem>().Add(new KitchenTicketItem
            {
                TenantId = order.TenantId,
                BranchId = order.BranchId,
                KitchenTicketId = ticket.Id,
                OrderItemId = line.Id,
                ItemName = string.IsNullOrWhiteSpace(kitchenName) ? line.ItemName : kitchenName,
                VariantName = line.VariantName,
                Quantity = line.Quantity,
                ModifiersText = text.Length == 0 ? null : text,
                Notes = line.Notes,
                Status = KitchenTicketItemStatus.New,
            });

            line.Status = OrderItemStatus.Sent;
            line.KitchenTicketId = ticket.Id;
            line.SentToKitchenAt = now;
        }

        var from = order.Status.ToString();

        if (order.Status != OrderStatus.InKitchen)
        {
            order.Status = OrderStatus.InKitchen;
            order.ConfirmedAt ??= now;
            OrderRules.AddHistory(db, order, from, OrderStatus.InKitchen, userId, now, $"Ticket {ticket.TicketNumber}");
        }

        audit.Add(
            "order.sent_to_kitchen",
            "Order",
            order.Id,
            newValues: new { order.OrderNumber, ticket.TicketNumber, Items = fresh.Count },
            branchId: order.BranchId);

        await notifications.NewOrderAsync(order, ticket.TableName, fresh.Count, userId, ct);

        if (await OrderLoader.TrySaveAsync(db, ct) is not null)
        {
            throw OrderRules.Changed();
        }

        notifications.Flush();

        return new SendToKitchenResultDto(await OrderReader.ReadAsync(db, order.Id, ct), [ticket.TicketNumber], fresh.Count);
    }
}

// ----- Hold and resume -----

/// <summary>Only an order that nothing was sent for yet can be put on hold. A dine-in order keeps its table.</summary>
[RequirePermission(Permissions.OrderCreate)]
[RequireActiveLicense]
public sealed record HoldOrderCommand(Guid OrderId) : IRequest<OrderDto>;

internal sealed class HoldOrderHandler(IApplicationDbContext db, ICurrentUser current, IClock clock, AuditTrail audit)
    : IRequestHandler<HoldOrderCommand, OrderDto>
{
    public async Task<OrderDto> HandleAsync(HoldOrderCommand request, CancellationToken ct)
    {
        var userId = current.UserId ?? throw new UnauthorizedException("unauthenticated", "Please sign in to continue.");
        var order = await OrderLoader.LoadOpenAsync(db, request.OrderId, ct);

        if (order.Status == OrderStatus.Held)
        {
            return await OrderReader.ReadAsync(db, order.Id, ct);
        }

        if (order.Status != OrderStatus.Draft)
        {
            throw new RequestRejectedException("hold_not_allowed", "Only an order that was not sent to the kitchen yet can be put on hold.");
        }

        order.Status = OrderStatus.Held;
        OrderRules.AddHistory(db, order, OrderStatus.Draft.ToString(), OrderStatus.Held, userId, clock.UtcNow);
        audit.Add("order.held", "Order", order.Id, newValues: new { order.OrderNumber }, branchId: order.BranchId);

        if (await OrderLoader.TrySaveAsync(db, ct) is not null)
        {
            throw OrderRules.Changed();
        }

        return await OrderReader.ReadAsync(db, order.Id, ct);
    }
}

[RequirePermission(Permissions.OrderCreate)]
[RequireActiveLicense]
public sealed record ResumeOrderCommand(Guid OrderId) : IRequest<OrderDto>;

internal sealed class ResumeOrderHandler(IApplicationDbContext db, ICurrentUser current, IClock clock, AuditTrail audit)
    : IRequestHandler<ResumeOrderCommand, OrderDto>
{
    public async Task<OrderDto> HandleAsync(ResumeOrderCommand request, CancellationToken ct)
    {
        var userId = current.UserId ?? throw new UnauthorizedException("unauthenticated", "Please sign in to continue.");
        var order = await OrderLoader.LoadOpenAsync(db, request.OrderId, ct);

        if (order.Status != OrderStatus.Held)
        {
            return await OrderReader.ReadAsync(db, order.Id, ct);
        }

        order.Status = OrderStatus.Draft;
        OrderRules.AddHistory(db, order, OrderStatus.Held.ToString(), OrderStatus.Draft, userId, clock.UtcNow);
        audit.Add("order.resumed", "Order", order.Id, newValues: new { order.OrderNumber }, branchId: order.BranchId);

        if (await OrderLoader.TrySaveAsync(db, ct) is not null)
        {
            throw OrderRules.Changed();
        }

        return await OrderReader.ReadAsync(db, order.Id, ct);
    }
}

// ----- Discount -----

/// <summary>
/// A discount on one line or on the whole bill, in percent or as an amount. A user may give it when they have
/// Discount.Apply and it is inside the limits of their role (ApprovalLimit). Otherwise a manager's PIN approval is needed
/// (the screen gets it from IApprovalService and sends its id). A value of 0 removes the discount.
/// </summary>
[RequirePermission(Permissions.OrderCreate)]
[RequireActiveLicense]
public sealed record ApplyDiscountCommand(ApplyDiscountRequest Discount) : IRequest<OrderDto>;

internal sealed class ApplyDiscountValidator : AbstractValidator<ApplyDiscountCommand>
{
    public ApplyDiscountValidator()
    {
        RuleFor(x => x.Discount).NotNull();

        When(x => x.Discount is not null, () =>
        {
            RuleFor(x => x.Discount.DiscountType)
                .Must(t => string.Equals(t, "Percent", StringComparison.OrdinalIgnoreCase) || string.Equals(t, "Amount", StringComparison.OrdinalIgnoreCase))
                .WithMessage("The discount must be a percent or an amount.");

            RuleFor(x => x.Discount.Value).GreaterThanOrEqualTo(0m).LessThanOrEqualTo(OrderRules.MaxPrice);

            RuleFor(x => x.Discount.Value).LessThanOrEqualTo(100m)
                .When(x => string.Equals(x.Discount.DiscountType, "Percent", StringComparison.OrdinalIgnoreCase))
                .WithMessage("A percent discount cannot be more than 100.");

            RuleFor(x => x.Discount.Reason).MaximumLength(300);
        });
    }
}

internal sealed class ApplyDiscountHandler(
    IApplicationDbContext db,
    ICurrentUser current,
    OrderTotalsService totals,
    OrderApprovalChecker approvals,
    AuditTrail audit) : IRequestHandler<ApplyDiscountCommand, OrderDto>
{
    public async Task<OrderDto> HandleAsync(ApplyDiscountCommand command, CancellationToken ct)
    {
        var request = command.Discount;
        var userId = current.UserId ?? throw new UnauthorizedException("unauthenticated", "Please sign in to continue.");

        var order = await OrderLoader.LoadOpenAsync(db, request.OrderId, ct);
        OrderLoader.RequireEditable(order);

        var type = Enum.Parse<OrderDiscountType>(request.DiscountType, true);
        var lines = await db.Set<OrderItem>().Where(i => i.OrderId == order.Id).ToListAsync(ct);
        var discounts = await db.Set<OrderDiscount>().Where(d => d.OrderId == order.Id).ToListAsync(ct);
        var removing = request.Value <= 0m;

        decimal amount;
        decimal baseAmount;
        OrderItem? line = null;

        if (request.OrderItemId is { } lineId)
        {
            line = lines.FirstOrDefault(l => l.Id == lineId && !l.IsVoided)
                ?? throw new RequestRejectedException("line_not_found", "This line is not on the order.");

            if (line.MenuItemId is { } menuId
                && await db.Set<MenuItem>().AsNoTracking().AnyAsync(m => m.Id == menuId && !m.AllowDiscount, ct))
            {
                throw new RequestRejectedException("discount_not_allowed", $"{line.ItemName} does not allow discounts.");
            }

            baseAmount = line.LineTotal + line.DiscountAmount;

            foreach (var old in discounts.Where(d => d.OrderItemId == line.Id).ToList())
            {
                db.Set<OrderDiscount>().Remove(old);
                discounts.Remove(old);
            }

            amount = removing
                ? 0m
                : type == OrderDiscountType.Percent
                    ? Math.Round(baseAmount * request.Value / 100m, 2, MidpointRounding.AwayFromZero)
                    : Math.Min(request.Value, baseAmount);

            line.DiscountAmount = amount;
            line.LineTotal = baseAmount - amount;
        }
        else
        {
            foreach (var old in discounts.Where(d => d.OrderItemId is null).ToList())
            {
                db.Set<OrderDiscount>().Remove(old);
                discounts.Remove(old);
            }

            baseAmount = await totals.DiscountableBaseAsync(lines, ct);

            amount = removing
                ? 0m
                : type == OrderDiscountType.Percent
                    ? Math.Round(baseAmount * request.Value / 100m, 2, MidpointRounding.AwayFromZero)
                    : Math.Min(request.Value, baseAmount);
        }

        Guid? approvedBy = null;

        if (!removing)
        {
            var percentEquivalent = type == OrderDiscountType.Percent
                ? request.Value
                : baseAmount <= 0m ? 100m : amount / baseAmount * 100m;

            if (await NeedsApprovalAsync(userId, percentEquivalent, amount, ct))
            {
                approvedBy = await approvals.VerifyAsync(request.ApprovalId, ApprovalLogApprovalType.Discount, order.Id, amount, ct);
            }

            var row = new OrderDiscount
            {
                TenantId = order.TenantId,
                BranchId = order.BranchId,
                OrderId = order.Id,
                OrderItemId = line?.Id,
                DiscountType = type,
                Value = request.Value,
                Amount = amount,
                Reason = OrderRules.Clean(request.Reason),
                ApprovedBy = approvedBy,
            };

            db.Set<OrderDiscount>().Add(row);
            discounts.Add(row);
        }

        await totals.RecalculateAsync(order, lines, discounts, ct);

        audit.Add(
            removing ? "order.discount.removed" : "order.discount.applied",
            "Order",
            order.Id,
            newValues: new
            {
                order.OrderNumber,
                Scope = line is null ? "Bill" : "Line",
                Line = line?.ItemName,
                Type = type.ToString(),
                request.Value,
                Amount = amount,
                ApprovedBy = approvedBy,
                order.TotalAmount,
            },
            branchId: order.BranchId);

        if (await OrderLoader.TrySaveAsync(db, ct) is not null)
        {
            throw OrderRules.Changed();
        }

        return await OrderReader.ReadAsync(db, order.Id, ct);
    }

    /// <summary>
    /// A discount needs a manager when the user may not give discounts at all, or it is above the limits of all
    /// their roles. The Owner and the SuperAdmin have no limit.
    /// </summary>
    private async Task<bool> NeedsApprovalAsync(Guid userId, decimal percent, decimal amount, CancellationToken ct)
    {
        if (!current.HasPermission(Permissions.DiscountApply))
        {
            return true;
        }

        if (current.IsSuperAdmin)
        {
            return false;
        }

        var roles = await db.UserRoles.AsNoTracking()
            .Where(ur => ur.UserId == userId)
            .Select(ur => new { ur.RoleId, ur.Role.Name, ur.Role.IsSystem })
            .ToListAsync(ct);

        if (roles.Any(r => r.IsSystem && r.Name == SystemRoles.Owner))
        {
            return false;
        }

        var roleIds = roles.Select(r => r.RoleId).ToList();
        var limits = await db.Set<ApprovalLimit>().AsNoTracking().Where(l => roleIds.Contains(l.RoleId)).ToListAsync(ct);

        var maxPercent = limits.Select(l => l.MaxDiscountPercent).DefaultIfEmpty(0m).Max();
        var maxAmount = limits.Select(l => l.MaxDiscountAmount).DefaultIfEmpty(0m).Max();

        return percent > maxPercent || amount > maxAmount;
    }
}

// ----- Void one line -----

/// <summary>
/// A line that was already sent to the kitchen is voided with a compulsory reason. The user needs Order.Void,
/// or a manager's PIN approval. A line that was not sent yet is simply removed on the order screen.
/// </summary>
[RequirePermission(Permissions.OrderCreate)]
[RequireActiveLicense]
public sealed record VoidOrderItemCommand(VoidOrderItemRequest Void) : IRequest<OrderDto>;

internal sealed class VoidOrderItemValidator : AbstractValidator<VoidOrderItemCommand>
{
    public VoidOrderItemValidator()
    {
        RuleFor(x => x.Void).NotNull();
        RuleFor(x => x.Void.Note).MaximumLength(300).When(x => x.Void is not null);
    }
}

internal sealed class VoidOrderItemHandler(
    IApplicationDbContext db,
    ICurrentUser current,
    OrderTotalsService totals,
    OrderApprovalChecker approvals,
    AuditTrail audit) : IRequestHandler<VoidOrderItemCommand, OrderDto>
{
    public async Task<OrderDto> HandleAsync(VoidOrderItemCommand command, CancellationToken ct)
    {
        var request = command.Void;
        var userId = current.UserId ?? throw new UnauthorizedException("unauthenticated", "Please sign in to continue.");

        var order = await OrderLoader.LoadOpenAsync(db, request.OrderId, ct);
        OrderLoader.RequireEditable(order);

        var lines = await db.Set<OrderItem>().Where(i => i.OrderId == order.Id).ToListAsync(ct);

        var line = lines.FirstOrDefault(l => l.Id == request.OrderItemId && !l.IsVoided)
            ?? throw new RequestRejectedException("line_not_found", "This line is not on the order.");

        if (line.Status == OrderItemStatus.New)
        {
            throw new RequestRejectedException("line_not_sent", "This line was not sent to the kitchen yet. Remove it from the order instead.");
        }

        var reason = await OrderRules.ResolveReasonAsync(db, ReasonCodeReasonType.Void, request.ReasonId, request.Note, required: true, ct);

        Guid? approvedBy = null;

        if (!current.HasPermission(Permissions.OrderVoid))
        {
            approvedBy = await approvals.VerifyAsync(request.ApprovalId, ApprovalLogApprovalType.Void, order.Id, null, ct);
        }

        line.IsVoided = true;
        line.Status = OrderItemStatus.Voided;
        line.VoidReasonId = reason.Id;
        line.VoidReasonNote = reason.Note;
        line.VoidedBy = userId;
        line.ApprovedBy = approvedBy;

        // The kitchen must see that the item is cancelled.
        var ticketItems = await db.Set<KitchenTicketItem>().Where(t => t.OrderItemId == line.Id).ToListAsync(ct);

        foreach (var ticketItem in ticketItems)
        {
            ticketItem.IsCancelled = true;
            ticketItem.Status = KitchenTicketItemStatus.Cancelled;
        }

        var discounts = await db.Set<OrderDiscount>().Where(d => d.OrderId == order.Id).ToListAsync(ct);

        foreach (var old in discounts.Where(d => d.OrderItemId == line.Id).ToList())
        {
            db.Set<OrderDiscount>().Remove(old);
            discounts.Remove(old);
        }

        await totals.RecalculateAsync(order, lines, discounts, ct);

        audit.Add(
            "order.item.voided",
            "Order",
            order.Id,
            newValues: new { order.OrderNumber, Item = line.ItemName, line.Quantity, Reason = reason.Text, ApprovedBy = approvedBy },
            branchId: order.BranchId);

        if (await OrderLoader.TrySaveAsync(db, ct) is not null)
        {
            throw OrderRules.Changed();
        }

        return await OrderReader.ReadAsync(db, order.Id, ct);
    }
}

// ----- Cancel the whole order -----

/// <summary>
/// Cancels an order with a compulsory reason. When something was already sent to the kitchen the user needs Order.Void
/// or a manager's PIN approval. A paid order cannot be cancelled here (returns come with M20). Tables are freed.
/// </summary>
[RequirePermission(Permissions.OrderCreate)]
[RequireActiveLicense]
public sealed record CancelOrderCommand(CancelOrderRequest Cancel) : IRequest<bool>;

internal sealed class CancelOrderValidator : AbstractValidator<CancelOrderCommand>
{
    public CancelOrderValidator()
    {
        RuleFor(x => x.Cancel).NotNull();
        RuleFor(x => x.Cancel.Note).MaximumLength(300).When(x => x.Cancel is not null);
    }
}

internal sealed class CancelOrderHandler(
    IApplicationDbContext db,
    ICurrentUser current,
    IClock clock,
    TableStatusService tableStatus,
    OrderApprovalChecker approvals,
    AuditTrail audit) : IRequestHandler<CancelOrderCommand, bool>
{
    public async Task<bool> HandleAsync(CancelOrderCommand command, CancellationToken ct)
    {
        var request = command.Cancel;
        var userId = current.UserId ?? throw new UnauthorizedException("unauthenticated", "Please sign in to continue.");
        var now = clock.UtcNow;

        var order = await OrderLoader.LoadOpenAsync(db, request.OrderId, ct);

        if (order.PaidAmount > 0m)
        {
            throw new RequestRejectedException("order_paid", "This order has payments. It cannot be cancelled; use a return instead.");
        }

        var lines = await db.Set<OrderItem>().Where(i => i.OrderId == order.Id).ToListAsync(ct);
        var live = lines.Where(l => !l.IsVoided).ToList();
        var anySent = live.Any(l => l.Status != OrderItemStatus.New);

        // An empty order is just dropped; any other order needs a reason.
        var reason = await OrderRules.ResolveReasonAsync(db, ReasonCodeReasonType.Cancel, request.ReasonId, request.Note, required: live.Count > 0, ct);

        Guid? approvedBy = null;

        if (anySent && !current.HasPermission(Permissions.OrderVoid))
        {
            approvedBy = await approvals.VerifyAsync(request.ApprovalId, ApprovalLogApprovalType.Void, order.Id, null, ct);
        }

        var from = order.Status.ToString();

        order.Status = OrderStatus.Cancelled;
        order.CancelledAt = now;
        order.CancelledBy = userId;
        order.CancelReasonId = reason.Id;
        order.CancelReasonNote = reason.Note;

        // Kitchen tickets that are still open are cancelled, so the kitchen stops cooking.
        var tickets = await db.Set<KitchenTicket>()
            .Where(t => t.OrderId == order.Id && t.Status != KitchenTicketStatus.Served && t.Status != KitchenTicketStatus.Cancelled)
            .ToListAsync(ct);

        if (tickets.Count > 0)
        {
            var ticketIds = tickets.Select(t => t.Id).ToList();
            var ticketItems = await db.Set<KitchenTicketItem>().Where(t => ticketIds.Contains(t.KitchenTicketId)).ToListAsync(ct);

            foreach (var item in ticketItems)
            {
                item.IsCancelled = true;
                item.Status = KitchenTicketItemStatus.Cancelled;
            }

            foreach (var ticket in tickets)
            {
                ticket.Status = KitchenTicketStatus.Cancelled;
            }
        }

        var tableIds = await db.Set<OrderTable>().AsNoTracking().Where(t => t.OrderId == order.Id).Select(t => t.TableId).ToListAsync(ct);

        foreach (var tableId in tableIds)
        {
            await tableStatus.ReleaseAsync(tableId, order.Id, ct);
        }

        OrderRules.AddHistory(db, order, from, OrderStatus.Cancelled, userId, now, reason.Text);

        audit.Add(
            "order.cancelled",
            "Order",
            order.Id,
            newValues: new { order.OrderNumber, Reason = reason.Text, Lines = live.Count, SentToKitchen = anySent, ApprovedBy = approvedBy, order.TotalAmount },
            branchId: order.BranchId);

        if (await OrderLoader.TrySaveAsync(db, ct) is not null)
        {
            throw OrderRules.Changed();
        }

        return true;
    }
}

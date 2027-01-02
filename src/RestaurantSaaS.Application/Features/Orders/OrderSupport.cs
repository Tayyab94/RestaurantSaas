using Microsoft.EntityFrameworkCore;
using RestaurantSaaS.Application.Abstractions;
using RestaurantSaaS.Application.Common.Exceptions;
using RestaurantSaaS.Application.Features.Settings;
using RestaurantSaaS.Contracts.Dtos;
using RestaurantSaaS.Domain.Entities;
using RestaurantSaaS.Domain.Enums;

namespace RestaurantSaaS.Application.Features.Orders;

/// <summary>Small rules and helpers shared by the order use cases (M09).</summary>
internal static class OrderRules
{
    public const int MaxLines = 100;

    public const decimal MaxQuantity = 999m;

    public const decimal MaxPrice = 100_000_000m;

    /// <summary>How long a manager PIN approval can be used for the action it was given for.</summary>
    public static readonly TimeSpan ApprovalLifetime = TimeSpan.FromMinutes(10);

    /// <summary>Orders that are not finished.</summary>
    public static readonly OrderStatus[] OpenStatuses =
    [
        OrderStatus.Draft, OrderStatus.Held, OrderStatus.PendingApproval, OrderStatus.Confirmed,
        OrderStatus.InKitchen, OrderStatus.Ready, OrderStatus.Served,
    ];

    public static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    public static RequestRejectedException NotFound() => new("order_not_found", "The order does not exist.");

    public static RequestRejectedException Changed() =>
        new("order_changed", "The order was changed by someone else at the same time. Please open it again and retry.");

    /// <summary>The business day of the business, in its own time zone (the same zone the number sequences use).</summary>
    public static async Task<DateOnly> BusinessDateAsync(IApplicationDbContext db, Guid tenantId, DateTime utcNow, CancellationToken ct)
    {
        var zoneId = await db.Tenants.AsNoTracking()
            .Where(t => t.Id == tenantId)
            .Select(t => t.TimeZone)
            .FirstOrDefaultAsync(ct);

        var value = DateTime.SpecifyKind(utcNow, DateTimeKind.Utc);

        try
        {
            if (!string.IsNullOrWhiteSpace(zoneId))
            {
                value = TimeZoneInfo.ConvertTimeFromUtc(value, TimeZoneInfo.FindSystemTimeZoneById(zoneId));
            }
        }
        catch (TimeZoneNotFoundException)
        {
        }
        catch (InvalidTimeZoneException)
        {
        }

        // M15: the business day ends at the cut-off hour, not at midnight.
        var cutoffText = await db.Set<Setting>().AsNoTracking()
            .Where(s => s.TenantId == tenantId && s.BranchId == null && s.Key == SettingKeys.DayCutoffHour)
            .Select(s => s.Value)
            .FirstOrDefaultAsync(ct);

        if (int.TryParse(cutoffText, out var cutoff) && cutoff is > 0 and < 12)
        {
            value = value.AddHours(-cutoff);
        }

        return DateOnly.FromDateTime(value);
    }

    public static void AddHistory(IApplicationDbContext db, Order order, string from, OrderStatus to, Guid userId, DateTime now, string? note = null) =>
        db.Set<OrderStatusHistory>().Add(new OrderStatusHistory
        {
            TenantId = order.TenantId,
            BranchId = order.BranchId,
            OrderId = order.Id,
            FromStatus = from,
            ToStatus = to.ToString(),
            ChangedBy = userId,
            ChangedAt = now,
            Note = note,
        });

    /// <summary>Checks a void or cancel reason: it must exist and be active, and a note is needed when the reason asks for one.</summary>
    public static async Task<(Guid? Id, string? Note, string Text)> ResolveReasonAsync(
        IApplicationDbContext db, ReasonCodeReasonType type, Guid? reasonId, string? note, bool required, CancellationToken ct)
    {
        var cleanNote = Clean(note);

        if (reasonId is null)
        {
            if (required)
            {
                throw new RequestRejectedException("reason_required", "Choose a reason.");
            }

            return (null, cleanNote, cleanNote ?? string.Empty);
        }

        var reason = await db.Set<ReasonCode>().AsNoTracking()
            .FirstOrDefaultAsync(r => r.Id == reasonId.Value && r.ReasonType == type && r.IsActive, ct)
            ?? throw new RequestRejectedException("reason_invalid", "This reason does not exist.");

        if (reason.RequiresNote && cleanNote is null)
        {
            throw new RequestRejectedException("reason_note_required", $"Please write a short note for \"{reason.Name}\".");
        }

        return (reason.Id, cleanNote, cleanNote is null ? reason.Name : $"{reason.Name}: {cleanNote}");
    }

    /// <summary>The line price before the line discount: (unit price + add-ons) x quantity.</summary>
    public static decimal Gross(decimal unitPrice, decimal quantity, IEnumerable<OrderItemModifier> modifiers) =>
        (unitPrice + modifiers.Sum(m => m.Price * m.Quantity)) * quantity;
}

/// <summary>
/// Works out the totals of an order again from its lines and discounts (FR-M09 and the M05 bill rules).
/// It uses <see cref="BillCalculator"/>: service charge, tax and rounding come from the business settings.
/// It changes the order in memory only; the caller saves.
/// </summary>
internal sealed class OrderTotalsService(IApplicationDbContext db, SettingStore settings)
{
    /// <summary>The amount a bill discount is worked out on: the lines (after their own discounts) of items that allow discounts.</summary>
    public async Task<decimal> DiscountableBaseAsync(IReadOnlyCollection<OrderItem> allLines, CancellationToken ct)
    {
        var lines = allLines.Where(l => !l.IsVoided && !l.IsDeleted).ToList();
        var menuIds = lines.Where(l => l.MenuItemId.HasValue).Select(l => l.MenuItemId!.Value).Distinct().ToList();

        var blocked = menuIds.Count == 0
            ? []
            : (await db.Set<MenuItem>().AsNoTracking()
                .Where(m => menuIds.Contains(m.Id) && !m.AllowDiscount)
                .Select(m => m.Id)
                .ToListAsync(ct)).ToHashSet();

        return lines
            .Where(l => l.MenuItemId is null || !blocked.Contains(l.MenuItemId.Value))
            .Sum(l => l.LineTotal);
    }

    public async Task RecalculateAsync(
        Order order,
        IReadOnlyCollection<OrderItem> allLines,
        IReadOnlyCollection<OrderDiscount> allDiscounts,
        CancellationToken ct)
    {
        var currencyCode = await db.Tenants.AsNoTracking()
            .Where(t => t.Id == order.TenantId)
            .Select(t => t.CurrencyCode)
            .FirstOrDefaultAsync(ct) ?? "PKR";

        var places = CurrencyCatalog.Find(currencyCode)?.DecimalPlaces ?? 2;

        var lines = allLines.Where(l => !l.IsVoided && !l.IsDeleted).ToList();
        var gross = lines.Sum(l => l.LineTotal + l.DiscountAmount);
        var lineDiscounts = lines.Sum(l => l.DiscountAmount);

        var discountable = await DiscountableBaseAsync(lines, ct);

        var orderDiscount = 0m;
        var billDiscount = allDiscounts.FirstOrDefault(d => d.OrderItemId is null && !d.IsDeleted);

        if (billDiscount is not null)
        {
            billDiscount.Amount = billDiscount.DiscountType == OrderDiscountType.Percent
                ? Math.Round(discountable * billDiscount.Value / 100m, places, MidpointRounding.AwayFromZero)
                : Math.Min(billDiscount.Value, discountable);

            orderDiscount = billDiscount.Amount;
        }

        var net = Math.Max(0m, gross - lineDiscounts - orderDiscount);

        var billing = await settings.GetBillingAsync(ct);

        // Every tax marked "Add to every new bill" is used (the M05 assumption).
        var rules = (await db.Set<TaxRate>().AsNoTracking().Where(t => t.IsDefault).OrderBy(t => t.Name).ToListAsync(ct))
            .Select(t => new BillTaxRule(t.Name, t.Rate, t.TaxType == TaxRateTaxType.Fixed, t.IsInclusive))
            .ToList();

        var result = BillCalculator.Calculate(
            net,
            billing.ServiceChargeEnabled ? billing.ServiceChargePercent : 0m,
            rules,
            new BillRounding(billing.RoundingMode, billing.RoundingStep),
            places);

        order.SubTotal = gross;
        order.DiscountAmount = lineDiscounts + orderDiscount;
        order.ServiceCharge = result.ServiceCharge;
        order.TaxAmount = result.Taxes.Sum(t => t.Amount);
        order.RoundOff = result.Rounding;
        order.TotalAmount = result.Total;
        order.BalanceAmount = result.Total - order.PaidAmount;
    }
}

/// <summary>
/// Checks that a manager PIN approval (M03) really belongs to this action. The screen asks for the PIN first
/// (<c>IApprovalService</c>) and then sends the approval id with the request; the server never trusts the screen.
/// </summary>
internal sealed class OrderApprovalChecker(IApplicationDbContext db, ICurrentUser current, IClock clock)
{
    /// <summary>Returns the id of the manager who approved.</summary>
    public async Task<Guid> VerifyAsync(Guid? approvalId, ApprovalLogApprovalType type, Guid orderId, decimal? amount, CancellationToken ct)
    {
        if (approvalId is null)
        {
            throw new RequestRejectedException("approval_required", "A manager's approval is needed for this.");
        }

        var userId = current.UserId ?? throw new UnauthorizedException("unauthenticated", "Please sign in to continue.");

        var log = await db.Set<ApprovalLog>().AsNoTracking().FirstOrDefaultAsync(a => a.Id == approvalId.Value, ct);

        var valid = log is not null
            && log.ApprovalType == type
            && log.ReferenceType == "Order"
            && log.ReferenceId == orderId
            && log.RequestedBy == userId
            && log.ApprovedAt >= clock.UtcNow - OrderRules.ApprovalLifetime
            && (amount is null || (log.Amount.HasValue && log.Amount.Value >= amount.Value));

        if (!valid)
        {
            throw new RequestRejectedException("approval_invalid", "This approval does not match the action, or it has expired. Ask the manager again.");
        }

        return log!.ApprovedBy;
    }
}

/// <summary>Reads one order as a DTO (used by every use case that returns the order).</summary>
internal static class OrderReader
{
    public static async Task<OrderDto> ReadAsync(IApplicationDbContext db, Guid orderId, CancellationToken ct)
    {
        var o = await db.Set<Order>().AsNoTracking()
            .Where(x => x.Id == orderId)
            .Select(x => new
            {
                x.Id,
                x.TenantId,
                x.BranchId,
                x.OrderNumber,
                x.OrderType,
                x.Source,
                x.Status,
                x.GuestCount,
                x.TokenNumber,
                x.CustomerId,
                x.CustomerName,
                x.CustomerPhone,
                x.WaiterId,
                WaiterName = x.Waiter.FullName,
                x.Notes,
                x.SubTotal,
                x.DiscountAmount,
                x.ServiceCharge,
                x.TaxAmount,
                x.RoundOff,
                x.TotalAmount,
                x.OpenedAt,
                x.ConfirmedAt,
            })
            .FirstOrDefaultAsync(ct)
            ?? throw OrderRules.NotFound();

        var tables = (await db.Set<OrderTable>().AsNoTracking()
                .Where(t => t.OrderId == orderId)
                .Select(t => new OrderTableDto(t.TableId, t.Table.TableNumber, t.Table.Name))
                .ToListAsync(ct))
            .OrderBy(t => t.TableNumber, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var items = await db.Set<OrderItem>().AsNoTracking()
            .Where(i => i.OrderId == orderId)
            .OrderBy(i => i.SortOrder).ThenBy(i => i.Id)
            .Select(i => new
            {
                i.Id,
                i.MenuItemId,
                i.VariantId,
                i.ItemName,
                i.VariantName,
                i.UnitPrice,
                i.Quantity,
                i.Notes,
                i.DiscountAmount,
                i.LineTotal,
                i.Status,
                i.IsVoided,
                VoidReason = i.VoidReason != null ? i.VoidReason.Name : i.VoidReasonNote,
                i.SentToKitchenAt,
            })
            .ToListAsync(ct);

        var lineIds = items.Select(i => i.Id).ToList();

        var modifiers = lineIds.Count == 0
            ? []
            : await db.Set<OrderItemModifier>().AsNoTracking()
                .Where(m => lineIds.Contains(m.OrderItemId))
                .OrderBy(m => m.CreatedAt).ThenBy(m => m.Id)
                .Select(m => new { m.OrderItemId, m.ModifierId, m.ModifierName, m.Price, m.Quantity })
                .ToListAsync(ct);

        var lines = items
            .Select(i => new OrderLineDto(
                i.Id, i.MenuItemId, i.VariantId, i.ItemName, i.VariantName, i.UnitPrice, i.Quantity, i.Notes,
                modifiers.Where(m => m.OrderItemId == i.Id).Select(m => new OrderLineModifierDto(m.ModifierId, m.ModifierName, m.Price, m.Quantity)).ToList(),
                i.DiscountAmount, i.LineTotal, i.Status.ToString(), i.IsVoided, i.VoidReason, i.SentToKitchenAt))
            .ToList();

        var discounts = await db.Set<OrderDiscount>().AsNoTracking()
            .Where(d => d.OrderId == orderId)
            .OrderBy(d => d.CreatedAt).ThenBy(d => d.Id)
            .Select(d => new OrderDiscountDto(d.Id, d.OrderItemId, d.DiscountType.ToString(), d.Value, d.Amount, d.Reason))
            .ToListAsync(ct);

        var currency = await db.Tenants.AsNoTracking()
            .Where(t => t.Id == o.TenantId)
            .Select(t => t.CurrencyCode)
            .FirstOrDefaultAsync(ct) ?? "PKR";

        return new OrderDto(
            o.Id, o.BranchId, o.OrderNumber, o.OrderType.ToString(), o.Source.ToString(), o.Status.ToString(), tables,
            o.GuestCount, o.TokenNumber, o.CustomerId, o.CustomerName, o.CustomerPhone, o.WaiterId, o.WaiterName,
            o.Notes, o.SubTotal, o.DiscountAmount, o.ServiceCharge, o.TaxAmount, o.RoundOff, o.TotalAmount, currency,
            lines, discounts, o.OpenedAt, o.ConfirmedAt);
    }
}

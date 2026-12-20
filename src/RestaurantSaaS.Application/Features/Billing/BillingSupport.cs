using Microsoft.EntityFrameworkCore;
using RestaurantSaaS.Application.Abstractions;
using RestaurantSaaS.Application.Common.Exceptions;
using RestaurantSaaS.Application.Features.Orders;
using RestaurantSaaS.Application.Features.Settings;
using RestaurantSaaS.Contracts.Dtos;
using RestaurantSaaS.Domain.Entities;
using RestaurantSaaS.Domain.Enums;

namespace RestaurantSaaS.Application.Features.Billing;

// M11 Billing and Payments: shared rules, the split arithmetic and the bill reader.

internal static class BillingRules
{
    /// <summary>An equal-split invoice has this label ("Part 1 of 3"). Item invoices never use it.</summary>
    public const string EqualLabelPrefix = "Part ";

    public const int MaxParts = 10;

    public static RequestRejectedException InvoiceNotFound() => new("invoice_not_found", "The invoice does not exist.");

    public static bool IsEqual(Invoice invoice) =>
        invoice.SplitLabel is { } label && label.StartsWith(EqualLabelPrefix, StringComparison.Ordinal);

    /// <summary>The order must be open and not on hold to be billed.</summary>
    public static void RequireBillable(Order order)
    {
        if (order.Status is OrderStatus.Completed or OrderStatus.Cancelled)
        {
            throw new RequestRejectedException("order_closed", "This order is already closed.");
        }

        if (order.Status == OrderStatus.Held)
        {
            throw new RequestRejectedException("order_held", "This order is on hold. Resume it first.");
        }

        if (order.Status == OrderStatus.PendingApproval)
        {
            throw new RequestRejectedException("order_closed", "This order is waiting for approval and cannot be billed.");
        }
    }

    public static async Task<int> PlacesAsync(IApplicationDbContext db, Guid tenantId, CancellationToken ct)
    {
        var currencyCode = await db.Tenants.AsNoTracking()
            .Where(t => t.Id == tenantId)
            .Select(t => t.CurrencyCode)
            .FirstOrDefaultAsync(ct) ?? "PKR";

        return CurrencyCatalog.Find(currencyCode)?.DecimalPlaces ?? 2;
    }
}

internal sealed record TaxPart(string Name, decimal Rate, decimal Amount, bool IsInclusive);

/// <summary>One invoice's share of the order totals. The parts of an order always add up to the order exactly.</summary>
internal sealed record Portion(
    decimal SubTotal, decimal Discount, decimal Service, decimal Tax, decimal RoundOff, decimal Total, decimal Taxable,
    IReadOnlyList<TaxPart> Taxes);

internal sealed record BillContext(
    int Places, decimal ServiceChargePercent, BillRounding Rounding, IReadOnlyList<BillTaxRule> Rules,
    IReadOnlyDictionary<string, Guid> TaxRateIds, IReadOnlyList<TaxPart> FullTaxes,
    decimal BillDiscount, decimal DiscountableAll, Order Order, IReadOnlyList<OrderItem> Lines);

/// <summary>
/// Splits the totals of an order into invoices. Rules (M11 assumptions):
/// - An invoice for some lines is worked out with <see cref="BillCalculator"/> on those lines (the bill discount is shared
///   by the discountable amount). A fixed tax is a flat amount per bill, so it is left for the last invoice.
/// - The invoice that takes the last unbilled lines gets what is left of every total, so the invoices of an order
///   always add up to the order total exactly.
/// - Equal parts: every part is the order divided by the number of parts, the last part takes the remainder.
/// </summary>
internal sealed class InvoiceMath(IApplicationDbContext db, SettingStore settings, OrderTotalsService totals)
{
    public async Task<BillContext> LoadAsync(Order order, IReadOnlyList<OrderItem> lines, CancellationToken ct)
    {
        var places = await BillingRules.PlacesAsync(db, order.TenantId, ct);
        var billing = await settings.GetBillingAsync(ct);
        var service = billing.ServiceChargeEnabled ? billing.ServiceChargePercent : 0m;
        var rounding = new BillRounding(billing.RoundingMode, billing.RoundingStep);

        var rates = await db.Set<TaxRate>().AsNoTracking().Where(t => t.IsDefault).OrderBy(t => t.Name).ToListAsync(ct);
        var rules = rates.Select(t => new BillTaxRule(t.Name, t.Rate, t.TaxType == TaxRateTaxType.Fixed, t.IsInclusive)).ToList();
        var ids = rates.GroupBy(t => t.Name).ToDictionary(g => g.Key, g => g.First().Id);

        // The same arithmetic as the order itself, so the parts add up to the stored order totals.
        var net = Math.Max(0m, order.SubTotal - order.DiscountAmount);
        var full = BillCalculator.Calculate(net, service, rules, rounding, places);

        var taxes = full.Taxes.Select(t => new TaxPart(t.Name, t.Rate, t.Amount, t.IsInclusive)).ToList();
        var difference = order.TaxAmount - taxes.Sum(t => t.Amount);

        if (difference != 0m && taxes.Count > 0)
        {
            taxes[0] = taxes[0] with { Amount = taxes[0].Amount + difference };
        }

        var lineDiscounts = lines.Sum(l => l.DiscountAmount);
        var discountable = await totals.DiscountableBaseAsync(lines, ct);

        return new BillContext(places, service, rounding, rules, ids, taxes, order.DiscountAmount - lineDiscounts, discountable, order, lines);
    }

    /// <summary>The invoice for some lines, when other lines stay unbilled.</summary>
    public async Task<Portion> ForItemsAsync(BillContext c, IReadOnlyList<OrderItem> subset, CancellationToken ct)
    {
        var gross = subset.Sum(l => l.LineTotal + l.DiscountAmount);
        var lineDiscounts = subset.Sum(l => l.DiscountAmount);

        var share = 0m;

        if (c.BillDiscount > 0m && c.DiscountableAll > 0m)
        {
            var discountable = await totals.DiscountableBaseAsync(subset, ct);
            share = Math.Round(c.BillDiscount * discountable / c.DiscountableAll, c.Places, MidpointRounding.AwayFromZero);
        }

        var net = Math.Max(0m, gross - lineDiscounts - share);
        var result = BillCalculator.Calculate(net, c.ServiceChargePercent, c.Rules.Where(r => !r.IsFixed).ToList(), c.Rounding, c.Places);
        var taxes = result.Taxes.Select(t => new TaxPart(t.Name, t.Rate, t.Amount, t.IsInclusive)).ToList();

        return new Portion(gross, lineDiscounts + share, result.ServiceCharge, taxes.Sum(t => t.Amount), result.Rounding, result.Total, net, taxes);
    }

    /// <summary>What is left of the order after the given invoices. Used by the invoice that takes the last lines.</summary>
    public Portion Remainder(BillContext c, IReadOnlyList<Portion> previous)
    {
        var o = c.Order;
        var net = Math.Max(0m, o.SubTotal - o.DiscountAmount);

        var taxes = c.FullTaxes
            .Select(t => t with { Amount = t.Amount - previous.Sum(p => p.Taxes.Where(x => x.Name == t.Name).Sum(x => x.Amount)) })
            .ToList();

        var portion = new Portion(
            o.SubTotal - previous.Sum(p => p.SubTotal),
            o.DiscountAmount - previous.Sum(p => p.Discount),
            o.ServiceCharge - previous.Sum(p => p.Service),
            o.TaxAmount - previous.Sum(p => p.Tax),
            o.RoundOff - previous.Sum(p => p.RoundOff),
            o.TotalAmount - previous.Sum(p => p.Total),
            net - previous.Sum(p => p.Taxable),
            taxes);

        if (portion.Total < 0m || portion.SubTotal < 0m)
        {
            throw new RequestRejectedException("split_failed", "This split cannot be worked out. Put the rest on one invoice or cancel the other invoices first.");
        }

        return portion;
    }

    /// <summary>n equal shares of the whole order. The last one takes the remainder.</summary>
    public List<Portion> EqualParts(BillContext c, int n)
    {
        var o = c.Order;
        var places = c.Places;
        decimal Part(decimal value) => Math.Round(value / n, places, MidpointRounding.AwayFromZero);

        var parts = new List<Portion>();

        for (var i = 0; i < n - 1; i++)
        {
            var taxes = c.FullTaxes.Select(t => t with { Amount = Part(t.Amount) }).ToList();
            var sub = Part(o.SubTotal);
            var discount = Part(o.DiscountAmount);
            var service = Part(o.ServiceCharge);
            var total = Part(o.TotalAmount);
            var added = taxes.Where(t => !t.IsInclusive).Sum(t => t.Amount);

            parts.Add(new Portion(
                sub, discount, service, taxes.Sum(t => t.Amount), total - (sub - discount + service + added), total,
                Part(Math.Max(0m, o.SubTotal - o.DiscountAmount)), taxes));
        }

        parts.Add(Remainder(c, parts));
        return parts;
    }
}

/// <summary>Reads the bill of an order for the screen.</summary>
internal static class BillReader
{
    public static async Task<BillDto> ReadAsync(IApplicationDbContext db, Guid orderId, CancellationToken ct)
    {
        var order = await db.Set<Order>().AsNoTracking().FirstOrDefaultAsync(o => o.Id == orderId, ct)
            ?? throw OrderRules.NotFound();

        var currencyCode = await db.Tenants.AsNoTracking()
            .Where(t => t.Id == order.TenantId)
            .Select(t => t.CurrencyCode)
            .FirstOrDefaultAsync(ct) ?? "PKR";

        var places = CurrencyCatalog.Find(currencyCode)?.DecimalPlaces ?? 2;

        var tables = await db.Set<OrderTable>().AsNoTracking()
            .Where(t => t.OrderId == order.Id)
            .Select(t => t.Table.TableNumber)
            .ToListAsync(ct);

        var lines = await db.Set<OrderItem>().AsNoTracking()
            .Where(i => i.OrderId == order.Id && !i.IsVoided)
            .OrderBy(i => i.SortOrder).ThenBy(i => i.Id)
            .ToListAsync(ct);

        var invoices = await db.Set<Invoice>().AsNoTracking()
            .Where(i => i.OrderId == order.Id && i.Status != InvoiceStatus.Void)
            .OrderBy(i => i.IssuedAt).ThenBy(i => i.InvoiceNumber)
            .ToListAsync(ct);

        var invoiceIds = invoices.Select(i => i.Id).ToList();

        var items = await db.Set<InvoiceItem>().AsNoTracking()
            .Where(i => invoiceIds.Contains(i.InvoiceId))
            .OrderBy(i => i.CreatedAt).ThenBy(i => i.Id)
            .ToListAsync(ct);

        var payments = await db.Set<Payment>().AsNoTracking()
            .Where(p => p.InvoiceId != null && invoiceIds.Contains(p.InvoiceId.Value) && p.Status == PaymentStatus.Completed)
            .OrderBy(p => p.PaidAt).ThenBy(p => p.PaymentNumber)
            .Select(p => new
            {
                p.InvoiceId,
                p.PaymentMethod.Name,
                p.PaymentMethod.MethodType,
                p.Amount,
                p.TenderedAmount,
                p.ChangeAmount,
                p.ReferenceNo,
                p.PaidAt,
            })
            .ToListAsync(ct);

        var methods = await db.Set<PaymentMethod>().AsNoTracking()
            .Where(m => m.IsActive && m.MethodType != PaymentMethodMethodType.Credit)
            .OrderBy(m => m.SortOrder).ThenBy(m => m.Name)
            .Select(m => new BillMethodDto(m.Id, m.Name, m.MethodType.ToString(), m.RequiresReference))
            .ToListAsync(ct);

        var billedIds = items.Where(i => i.OrderItemId.HasValue).Select(i => i.OrderItemId!.Value).ToHashSet();
        var anyEqual = invoices.Any(BillingRules.IsEqual);

        var unbilled = anyEqual
            ? []
            : lines.Where(l => !billedIds.Contains(l.Id))
                .Select(l => new BillLineDto(l.Id, l.ItemName, l.VariantName, l.Quantity, l.LineTotal))
                .ToList();

        var invoiceDtos = invoices.Select(i => new InvoiceDto(
            i.Id, i.InvoiceNumber, i.Status.ToString(), i.SplitLabel,
            i.SubTotal, i.DiscountAmount, i.ServiceCharge, i.TaxAmount, i.RoundOff, i.TotalAmount, i.PaidAmount, i.BalanceAmount,
            i.IssuedAt, i.PrintCount,
            items.Where(x => x.InvoiceId == i.Id)
                .Select(x => new BillLineDto(x.OrderItemId, x.ItemName, x.VariantName, x.Quantity, x.LineTotal))
                .ToList(),
            payments.Where(p => p.InvoiceId == i.Id)
                .Select(p => new BillPaymentDto(p.Name, p.MethodType.ToString(), p.Amount, p.TenderedAmount, p.ChangeAmount, p.ReferenceNo, p.PaidAt))
                .ToList())).ToList();

        return new BillDto(
            order.Id, order.BranchId, order.OrderNumber, order.Status.ToString(), order.OrderType.ToString(),
            tables.Count == 0 ? null : string.Join(", ", tables.OrderBy(n => n, StringComparer.OrdinalIgnoreCase)),
            order.CustomerName, currencyCode, places,
            order.SubTotal, order.DiscountAmount, order.ServiceCharge, order.TaxAmount, order.RoundOff, order.TotalAmount,
            order.PaidAmount, order.BalanceAmount,
            unbilled, invoiceDtos, methods,
            invoices.Count == 0 && order.TotalAmount > 0m && lines.Count > 0);
    }
}

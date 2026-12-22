using System.Globalization;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using RestaurantSaaS.Application.Abstractions;
using RestaurantSaaS.Application.Features.Billing;
using RestaurantSaaS.Application.Messaging;
using RestaurantSaaS.Application.Security;
using RestaurantSaaS.Contracts.Dtos;
using RestaurantSaaS.Domain.Entities;
using RestaurantSaaS.Domain.Enums;
using RestaurantSaaS.Domain.Security;
using static RestaurantSaaS.Application.Features.Reports.ReportTables;

namespace RestaurantSaaS.Application.Features.Reports;

// FR-M12-01, FR-M12-02 (the server part) and FR-M12-04: sales reports that always add up to the invoices.
//
// Rules (M12 assumptions, confirmed by the owner):
// - A sale is a sale invoice that is Paid or Part paid. The full invoice total counts, even for a part-paid invoice.
// - Dates are the invoice's BusinessDate. Branch null = all branches.
// - Item and category reports use the invoice lines. Lines of equal-split invoices have no item, so they are shown as one
//   separate row; this keeps the total equal to the invoices.
// - Waiter-wise uses the waiter who took the order (Order.WaiterId).
// - Every report returns a check: its total next to the same figure taken straight from the invoices.

[RequirePermission(Permissions.ReportView)]
public sealed record GetReportQuery(string Kind, Guid? BranchId, DateOnly From, DateOnly To) : IRequest<ReportDto>;

internal sealed class GetReportValidator : AbstractValidator<GetReportQuery>
{
    public GetReportValidator()
    {
        RuleFor(x => x.Kind)
            .Must(k => ReportKinds.All.Contains((k ?? string.Empty).Trim().ToLowerInvariant()))
            .WithMessage("This report does not exist.");

        RuleFor(x => x)
            .Must(x => x.From <= x.To)
            .WithMessage("The start date must not be after the end date.");

        RuleFor(x => x)
            .Must(x => x.To.DayNumber - x.From.DayNumber <= 366)
            .WithMessage("Choose a period of one year or less.");
    }
}

internal sealed class GetReportHandler(IApplicationDbContext db, ICurrentUser user) : IRequestHandler<GetReportQuery, ReportDto>
{
    private const string SoldNote = "Counts invoices that are paid or part paid. Cancelled and unpaid invoices are left out.";

    private sealed record Built(
        string Title, IReadOnlyList<ReportColumnDto> Columns, IReadOnlyList<ReportRowDto> Rows,
        string CheckLabel, decimal CheckReport, decimal CheckInvoices, IReadOnlyList<string> Notes);

    private sealed record Day(
        DateOnly Date, int Count, decimal Items, decimal Discount, decimal Service, decimal Delivery,
        decimal Tax, decimal RoundOff, decimal Total);

    public async Task<ReportDto> HandleAsync(GetReportQuery request, CancellationToken ct)
    {
        var tenantId = user.TenantId ?? Guid.Empty;
        var places = await BillingRules.PlacesAsync(db, tenantId, ct);

        var currency = await db.Tenants.AsNoTracking()
            .Where(t => t.Id == tenantId)
            .Select(t => t.CurrencyCode)
            .FirstOrDefaultAsync(ct) ?? "PKR";

        var scope = "All branches";

        if (request.BranchId is { } branchId)
        {
            scope = await db.Set<Branch>().AsNoTracking()
                .Where(b => b.Id == branchId)
                .Select(b => b.Name)
                .FirstOrDefaultAsync(ct) ?? "Branch";
        }

        var kind = request.Kind.Trim().ToLowerInvariant();
        var sold = ReportScope.SoldInvoices(db, request.BranchId, request.From, request.To);

        var built = kind switch
        {
            ReportKinds.Daily => await DailyAsync(sold, monthly: false, ct),
            ReportKinds.Monthly => await DailyAsync(sold, monthly: true, ct),
            ReportKinds.Items => await ItemsAsync(sold, byCategory: false, ct),
            ReportKinds.Categories => await ItemsAsync(sold, byCategory: true, ct),
            ReportKinds.Payments => await PaymentsAsync(sold, ct),
            ReportKinds.Waiters => await WaitersAsync(sold, ct),
            _ => await TaxAsync(sold, ct),
        };

        var totals = ReportTables.TotalsRow(built.Columns, built.Rows);
        var matches = Math.Round(built.CheckReport, places) == Math.Round(built.CheckInvoices, places);

        return new ReportDto(
            kind, built.Title, request.From, request.To, scope, currency, places,
            built.Columns, built.Rows, built.Rows.Count == 0 ? null : totals,
            new ReportCheckDto(built.CheckLabel, built.CheckReport, built.CheckInvoices, matches),
            built.Notes);
    }

    // ---- Daily and monthly sales -------------------------------------------------------------------------------

    private async Task<Built> DailyAsync(IQueryable<Invoice> sold, bool monthly, CancellationToken ct)
    {
        var raw = await sold
            .GroupBy(i => i.BusinessDate)
            .Select(g => new
            {
                Date = g.Key,
                Count = g.Count(),
                Items = g.Sum(i => i.SubTotal),
                Discount = g.Sum(i => i.DiscountAmount),
                Service = g.Sum(i => i.ServiceCharge),
                Delivery = g.Sum(i => i.DeliveryCharge),
                Tax = g.Sum(i => i.TaxAmount),
                Round = g.Sum(i => i.RoundOff),
                Total = g.Sum(i => i.TotalAmount),
            })
            .OrderBy(x => x.Date)
            .ToListAsync(ct);

        var days = raw
            .Select(x => new Day(x.Date, x.Count, x.Items, x.Discount, x.Service, x.Delivery, x.Tax, x.Round, x.Total))
            .ToList();

        IEnumerable<(string Label, Day Sum)> lines;

        if (monthly)
        {
            lines = days
                .GroupBy(d => new { d.Date.Year, d.Date.Month })
                .OrderBy(g => g.Key.Year).ThenBy(g => g.Key.Month)
                .Select(g => (
                    new DateOnly(g.Key.Year, g.Key.Month, 1).ToString("MMM yyyy", CultureInfo.InvariantCulture),
                    new Day(
                        new DateOnly(g.Key.Year, g.Key.Month, 1), g.Sum(d => d.Count), g.Sum(d => d.Items), g.Sum(d => d.Discount),
                        g.Sum(d => d.Service), g.Sum(d => d.Delivery), g.Sum(d => d.Tax), g.Sum(d => d.RoundOff), g.Sum(d => d.Total))));
        }
        else
        {
            lines = days.Select(d => (d.Date.ToString("dd MMM yyyy, ddd", CultureInfo.InvariantCulture), d));
        }

        // The delivery column only appears when a delivery charge exists (the Delivery module comes later).
        var showDelivery = days.Any(d => d.Delivery != 0m);

        var columns = new List<ReportColumnDto>
        {
            Col(monthly ? "Month" : "Date", Text),
            Col("Invoices", Count),
            Col("Items total", Money),
            Col("Discount", Money),
            Col("Service charge", Money),
        };

        if (showDelivery)
        {
            columns.Add(Col("Delivery charge", Money));
        }

        columns.Add(Col("Tax", Money));
        columns.Add(Col("Round off", Money));
        columns.Add(Col("Total sales", Money));

        var rows = new List<ReportRowDto>();

        foreach (var (label, sum) in lines)
        {
            var cells = new List<ReportCellDto>
            {
                Cells.T(label), Cells.N(sum.Count), Cells.N(sum.Items), Cells.N(sum.Discount), Cells.N(sum.Service),
            };

            if (showDelivery)
            {
                cells.Add(Cells.N(sum.Delivery));
            }

            cells.Add(Cells.N(sum.Tax));
            cells.Add(Cells.N(sum.RoundOff));
            cells.Add(Cells.N(sum.Total));
            rows.Add(new ReportRowDto(cells));
        }

        var invoiceTotal = await sold.SumAsync(i => i.TotalAmount, ct);

        return new Built(
            monthly ? "Monthly sales" : "Daily sales", columns, rows,
            "Total sales equals the total of the invoices", days.Sum(d => d.Total), invoiceTotal,
            [SoldNote]);
    }

    // ---- Item-wise and category-wise ---------------------------------------------------------------------------

    private async Task<Built> ItemsAsync(IQueryable<Invoice> sold, bool byCategory, CancellationToken ct)
    {
        var itemised = await db.Set<InvoiceItem>().AsNoTracking()
            .Where(ii => ii.OrderItemId != null && sold.Any(i => i.Id == ii.InvoiceId))
            .GroupBy(ii => new
            {
                MenuItemId = ii.OrderItem == null ? null : ii.OrderItem.MenuItemId,
                ii.ItemName,
                ii.VariantName,
            })
            .Select(g => new
            {
                g.Key.MenuItemId,
                g.Key.ItemName,
                g.Key.VariantName,
                Qty = g.Sum(x => x.Quantity),
                Gross = g.Sum(x => x.LineTotal + x.DiscountAmount),
                Discount = g.Sum(x => x.DiscountAmount),
                Net = g.Sum(x => x.LineTotal),
            })
            .ToListAsync(ct);

        // Lines of equal-split invoices ("ORD-0001 - share 1 of 3") have no item behind them.
        var unlisted = db.Set<InvoiceItem>().AsNoTracking()
            .Where(ii => ii.OrderItemId == null && sold.Any(i => i.Id == ii.InvoiceId));

        var unlistedGross = await unlisted.SumAsync(ii => ii.LineTotal + ii.DiscountAmount, ct);
        var unlistedDiscount = await unlisted.SumAsync(ii => ii.DiscountAmount, ct);
        var unlistedNet = await unlisted.SumAsync(ii => ii.LineTotal, ct);

        var columns = new List<ReportColumnDto>
        {
            Col(byCategory ? "Category" : "Item", Text),
            Col("Quantity", Qty),
            Col("Sales before discount", Money),
            Col("Line discount", Money),
            Col("Net sales", Money),
        };

        var rows = new List<ReportRowDto>();

        if (byCategory)
        {
            var itemIds = itemised.Where(x => x.MenuItemId != null).Select(x => x.MenuItemId!.Value).Distinct().ToList();

            var categoryOf = await db.Set<MenuItem>().AsNoTracking()
                .Where(m => itemIds.Contains(m.Id))
                .Select(m => new { m.Id, m.CategoryId })
                .ToDictionaryAsync(m => m.Id, m => m.CategoryId, ct);

            var names = await db.Set<MenuCategory>().AsNoTracking()
                .Select(c => new { c.Id, c.Name })
                .ToDictionaryAsync(c => c.Id, c => c.Name, ct);

            var groups = itemised
                .GroupBy(x =>
                    x.MenuItemId is { } id && categoryOf.TryGetValue(id, out var categoryId) && names.TryGetValue(categoryId, out var name)
                        ? name
                        : "Uncategorised")
                .Select(g => new { Name = g.Key, Qty = g.Sum(x => x.Qty), Gross = g.Sum(x => x.Gross), Discount = g.Sum(x => x.Discount), Net = g.Sum(x => x.Net) })
                .OrderBy(g => g.Name == "Uncategorised" ? 1 : 0).ThenByDescending(g => g.Net).ThenBy(g => g.Name);

            foreach (var group in groups)
            {
                rows.Add(new ReportRowDto([Cells.T(group.Name), Cells.N(group.Qty), Cells.N(group.Gross), Cells.N(group.Discount), Cells.N(group.Net)]));
            }
        }
        else
        {
            var ordered = itemised.OrderByDescending(x => x.Net).ThenBy(x => x.ItemName).ThenBy(x => x.VariantName).ToList();

            foreach (var line in ordered)
            {
                rows.Add(new ReportRowDto([
                    Cells.T(ItemLabel(line.ItemName, line.VariantName)), Cells.N(line.Qty), Cells.N(line.Gross), Cells.N(line.Discount), Cells.N(line.Net)]));
            }
        }

        if (unlistedGross != 0m || unlistedNet != 0m || unlistedDiscount != 0m)
        {
            rows.Add(new ReportRowDto([
                Cells.T("Equal-split bills (items not listed)"), Cells.Empty(), Cells.N(unlistedGross), Cells.N(unlistedDiscount), Cells.N(unlistedNet)]));
        }

        var invoiceItems = await sold.SumAsync(i => i.SubTotal, ct);

        return new Built(
            byCategory ? "Category-wise sales" : "Item-wise sales", columns, rows,
            "Sales before discount equals the items total of the invoices", rows.Sum(r => r.Cells[2].Number ?? 0m), invoiceItems,
            [
                SoldNote,
                "Amounts are for the item lines only. The bill discount, service charge and tax are not in the lines, so the net column is smaller than total sales.",
                "A bill split in equal parts has no item lines. Its amount is shown in its own row so the total stays equal to the invoices.",
            ]);
    }

    // ---- Payment methods ---------------------------------------------------------------------------------------

    private async Task<Built> PaymentsAsync(IQueryable<Invoice> sold, CancellationToken ct)
    {
        var raw = await db.Set<Payment>().AsNoTracking()
            .Where(p => p.PaymentType == PaymentPaymentType.Sale
                        && p.Status == PaymentStatus.Completed
                        && p.InvoiceId != null
                        && sold.Any(i => i.Id == p.InvoiceId))
            .GroupBy(p => new { p.PaymentMethodId, p.PaymentMethod.Name })
            .Select(g => new { g.Key.Name, Count = g.Count(), Amount = g.Sum(p => p.Amount) })
            .ToListAsync(ct);

        var all = raw.Sum(x => x.Amount);

        var rows = raw
            .OrderByDescending(x => x.Amount).ThenBy(x => x.Name)
            .Select(x => new ReportRowDto([Cells.T(x.Name), Cells.N(x.Count), Cells.N(x.Amount), Cells.N(Share(x.Amount, all))]))
            .ToList();

        var columns = new List<ReportColumnDto>
        {
            Col("Payment method", Text),
            Col("Payments", Count),
            Col("Amount collected", Money),
            Col("Share", Percent),
        };

        var invoicePaid = await sold.SumAsync(i => i.PaidAmount, ct);

        return new Built(
            "Payment-method sales", columns, rows,
            "Amount collected equals the paid amount of the invoices", all, invoicePaid,
            [
                SoldNote,
                "Shows the money received per method. Cash is the amount kept, without the change given back.",
                "A part-paid invoice adds only what was paid so far, so this total can be smaller than total sales.",
            ]);
    }

    // ---- Waiter-wise -------------------------------------------------------------------------------------------

    private async Task<Built> WaitersAsync(IQueryable<Invoice> sold, CancellationToken ct)
    {
        var raw = await sold
            .GroupBy(i => i.OrderId == null ? (Guid?)null : i.Order!.WaiterId)
            .Select(g => new
            {
                WaiterId = g.Key,
                Count = g.Count(),
                Discount = g.Sum(i => i.DiscountAmount),
                Tax = g.Sum(i => i.TaxAmount),
                Total = g.Sum(i => i.TotalAmount),
            })
            .ToListAsync(ct);

        var ids = raw.Where(x => x.WaiterId != null).Select(x => x.WaiterId!.Value).ToList();

        var names = await db.Set<User>().AsNoTracking()
            .Where(u => ids.Contains(u.Id))
            .Select(u => new { u.Id, u.FullName })
            .ToDictionaryAsync(u => u.Id, u => u.FullName, ct);

        var all = raw.Sum(x => x.Total);

        var rows = raw
            .Select(x => new
            {
                Name = x.WaiterId is { } id ? (names.TryGetValue(id, out var name) ? name : "Unknown user") : "No order",
                x.Count, x.Discount, x.Tax, x.Total,
            })
            .OrderByDescending(x => x.Total).ThenBy(x => x.Name)
            .Select(x => new ReportRowDto([
                Cells.T(x.Name), Cells.N(x.Count), Cells.N(x.Discount), Cells.N(x.Tax), Cells.N(x.Total), Cells.N(Share(x.Total, all))]))
            .ToList();

        var columns = new List<ReportColumnDto>
        {
            Col("Waiter", Text),
            Col("Invoices", Count),
            Col("Discount", Money),
            Col("Tax", Money),
            Col("Total sales", Money),
            Col("Share", Percent),
        };

        var invoiceTotal = await sold.SumAsync(i => i.TotalAmount, ct);

        return new Built(
            "Waiter-wise sales", columns, rows,
            "Total sales equals the total of the invoices", all, invoiceTotal,
            [SoldNote, "The waiter is the user who took the order."]);
    }

    // ---- Tax ---------------------------------------------------------------------------------------------------

    private async Task<Built> TaxAsync(IQueryable<Invoice> sold, CancellationToken ct)
    {
        var raw = await db.Set<InvoiceTax>().AsNoTracking()
            .Where(t => sold.Any(i => i.Id == t.InvoiceId))
            .GroupBy(t => new { t.TaxName, t.Rate })
            .Select(g => new
            {
                g.Key.TaxName,
                g.Key.Rate,
                Invoices = g.Count(),
                Taxable = g.Sum(t => t.TaxableAmount),
                Tax = g.Sum(t => t.TaxAmount),
            })
            .ToListAsync(ct);

        var rows = raw
            .OrderBy(x => x.TaxName).ThenBy(x => x.Rate)
            .Select(x => new ReportRowDto([Cells.T(x.TaxName), Cells.N(x.Rate), Cells.N(x.Invoices), Cells.N(x.Taxable), Cells.N(x.Tax)]))
            .ToList();

        var columns = new List<ReportColumnDto>
        {
            Col("Tax", Text),
            Col("Rate", Percent),
            Col("Invoices", Count),
            Col("Taxable amount", Money, total: false),
            Col("Tax amount", Money),
        };

        var invoiceTax = await sold.SumAsync(i => i.TaxAmount, ct);

        return new Built(
            "Tax report", columns, rows,
            "Tax amount equals the tax of the invoices", raw.Sum(x => x.Tax), invoiceTax,
            [SoldNote, "The taxable amount is not added up: one amount can carry more than one tax."]);
    }
}

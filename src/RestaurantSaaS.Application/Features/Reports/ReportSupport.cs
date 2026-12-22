using Microsoft.EntityFrameworkCore;
using RestaurantSaaS.Application.Abstractions;
using RestaurantSaaS.Contracts.Dtos;
using RestaurantSaaS.Domain.Entities;
using RestaurantSaaS.Domain.Enums;

namespace RestaurantSaaS.Application.Features.Reports;

// M12 Basic Reports and Dashboard: the one definition of "a sale" and small helpers shared by the reports and the dashboard.

internal static class ReportScope
{
    /// <summary>
    /// The invoices that count as sales: sale invoices that are Paid or Part paid, for the given business dates.
    /// Cancelled (Void) and unpaid (Open) invoices are not sales. Every report and the dashboard start from this query,
    /// so their totals can always be matched to the invoices. <c>branchId</c> null means all branches.
    /// </summary>
    public static IQueryable<Invoice> SoldInvoices(IApplicationDbContext db, Guid? branchId, DateOnly from, DateOnly to)
    {
        var query = db.Set<Invoice>().AsNoTracking()
            .Where(i => i.InvoiceType == InvoiceInvoiceType.Sale
                        && (i.Status == InvoiceStatus.Paid || i.Status == InvoiceStatus.PartiallyPaid)
                        && i.BusinessDate >= from
                        && i.BusinessDate <= to);

        if (branchId is { } branch)
        {
            query = query.Where(i => i.BranchId == branch);
        }

        return query;
    }
}

internal static class Cells
{
    public static ReportCellDto T(string text) => new(text, null);

    public static ReportCellDto N(decimal value) => new(null, value);

    public static ReportCellDto Empty() => new(null, null);
}

internal static class ReportTables
{
    public const string Text = "text";
    public const string Money = "money";
    public const string Qty = "qty";
    public const string Count = "count";
    public const string Percent = "percent";

    public static ReportColumnDto Col(string header, string format, bool total = true) => new(header, format, total && format != Text && format != Percent);

    /// <summary>The first column is the label ("Total"); every other column with HasTotal is added up.</summary>
    public static ReportRowDto TotalsRow(IReadOnlyList<ReportColumnDto> columns, IReadOnlyList<ReportRowDto> rows)
    {
        var cells = new List<ReportCellDto>(columns.Count);

        for (var c = 0; c < columns.Count; c++)
        {
            if (c == 0)
            {
                cells.Add(Cells.T("Total"));
            }
            else if (!columns[c].HasTotal)
            {
                cells.Add(Cells.Empty());
            }
            else
            {
                var column = c;
                cells.Add(Cells.N(rows.Sum(r => r.Cells[column].Number ?? 0m)));
            }
        }

        return new ReportRowDto(cells);
    }

    public static decimal Share(decimal part, decimal whole) =>
        whole == 0m ? 0m : Math.Round(part * 100m / whole, 1, MidpointRounding.AwayFromZero);

    public static string ItemLabel(string name, string? variant) =>
        string.IsNullOrWhiteSpace(variant) ? name : $"{name} ({variant})";
}

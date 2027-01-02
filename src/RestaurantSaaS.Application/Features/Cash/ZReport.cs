using RestaurantSaaS.Contracts.Dtos;

namespace RestaurantSaaS.Application.Features.Cash;

internal sealed record ZInvoice(decimal SubTotal, decimal Discount, decimal Service, decimal Delivery, decimal Tax, decimal RoundOff, decimal Total);

/// <summary>Kind is Cash, Card, Online or Other.</summary>
internal sealed record ZPayment(string Method, string Kind, decimal Amount);

internal sealed record ZShift(decimal Opening, decimal CashSales, decimal CashIn, decimal CashOut, decimal Expected, decimal Counted);

internal sealed record ZTotals(
    decimal Sales, decimal Tax, decimal Discount, decimal Cash, decimal Card, decimal Online, decimal Paid,
    IReadOnlyList<ReportRowDto> Rows);

/// <summary>The arithmetic of the Z-report, without a database so that it can be tested.</summary>
internal static class ZReportMath
{
    public static ZTotals Build(IReadOnlyList<ZInvoice> invoices, IReadOnlyList<ZPayment> payments, IReadOnlyList<ZShift> shifts)
    {
        var rows = new List<ReportRowDto>();

        void Head(string text) => rows.Add(Row(text, null, null));
        void Line(string text, decimal amount, int? count = null) => rows.Add(Row(text, count, amount));

        var sales = invoices.Sum(i => i.Total);
        var tax = invoices.Sum(i => i.Tax);
        var discount = invoices.Sum(i => i.Discount);

        Head("SALES");
        Line("Items total", invoices.Sum(i => i.SubTotal));
        Line("Discount", -discount);
        Line("Service charge", invoices.Sum(i => i.Service));
        Line("Delivery charge", invoices.Sum(i => i.Delivery));
        Line("Tax", tax);
        Line("Round off", invoices.Sum(i => i.RoundOff));
        Line("Total sales (invoices)", sales, invoices.Count);

        Head("PAYMENTS");

        foreach (var group in payments.GroupBy(p => p.Method).OrderBy(g => g.Key))
        {
            Line(group.Key, group.Sum(p => p.Amount), group.Count());
        }

        var paid = payments.Sum(p => p.Amount);
        Line("Total payments", paid, payments.Count);

        // No shifts (turned off) means the drawer was not tracked: leave the section out.
        if (shifts.Count > 0)
        {
            Head("CASH DRAWER");
            Line("Opening cash", shifts.Sum(s => s.Opening), shifts.Count);
            Line("Cash sales", shifts.Sum(s => s.CashSales));
            Line("Cash in", shifts.Sum(s => s.CashIn));
            Line("Cash out", -shifts.Sum(s => s.CashOut));
            Line("Expected cash", shifts.Sum(s => s.Expected));
            Line("Counted cash", shifts.Sum(s => s.Counted));
            Line("Difference", shifts.Sum(s => s.Counted - s.Expected));
        }

        decimal Of(string kind) => payments.Where(p => p.Kind == kind).Sum(p => p.Amount);

        return new ZTotals(sales, tax, discount, Of("Cash"), Of("Card"), Of("Online"), paid, rows);
    }

    private static ReportRowDto Row(string text, int? count, decimal? amount) =>
        new([new ReportCellDto(text, null), new ReportCellDto(null, count), new ReportCellDto(null, amount)]);
}

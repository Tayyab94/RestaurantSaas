using RestaurantSaaS.Application.Features.Cash;

namespace RestaurantSaaS.UnitTests.Cash;

public sealed class ZReportMathTests
{
    [Fact]
    public void Totals_equal_the_invoices_and_the_payments()
    {
        ZInvoice[] invoices =
        [
            new(1000m, 100m, 50m, 0m, 45m, 0m, 995m),
            new(500m, 0m, 0m, 0m, 25m, 0m, 525m),
        ];
        ZPayment[] payments = [new("Cash", "Cash", 995m), new("Cash", "Cash", 25m), new("Card", "Card", 500m)];
        ZShift[] shifts = [new(2000m, 1020m, 100m, 300m, 2820m, 2800m)];

        var totals = ZReportMath.Build(invoices, payments, shifts);

        Assert.Equal(1520m, totals.Sales);
        Assert.Equal(totals.Sales, totals.Paid);
        Assert.Equal(1020m, totals.Cash);
        Assert.Equal(500m, totals.Card);
        Assert.Equal(70m, totals.Tax);
        Assert.Equal(100m, totals.Discount);
        Assert.Equal(-20m, totals.Rows.Single(r => r.Cells[0].Text == "Difference").Cells[2].Number);
    }

    [Fact]
    public void A_day_without_sales_is_zero()
    {
        var totals = ZReportMath.Build([], [], []);

        Assert.Equal(0m, totals.Sales);
        Assert.Equal(0m, totals.Paid);
        Assert.DoesNotContain(totals.Rows, r => r.Cells[0].Text == "CASH DRAWER");
    }
}

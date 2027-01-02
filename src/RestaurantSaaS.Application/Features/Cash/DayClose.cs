using System.Globalization;
using System.Text.Json;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using RestaurantSaaS.Application.Abstractions;
using RestaurantSaaS.Application.Common.Exceptions;
using RestaurantSaaS.Application.Features.Audit;
using RestaurantSaaS.Application.Features.Billing;
using RestaurantSaaS.Application.Features.Orders;
using RestaurantSaaS.Application.Features.Reports;
using RestaurantSaaS.Application.Features.Settings;
using RestaurantSaaS.Application.Messaging;
using RestaurantSaaS.Application.Security;
using RestaurantSaaS.Contracts.Dtos;
using RestaurantSaaS.Domain.Entities;
using RestaurantSaaS.Domain.Enums;
using RestaurantSaaS.Domain.Security;

namespace RestaurantSaaS.Application.Features.Cash;

// FR-M15-04, FR-M15-05 and FR-M15-07. A day can be closed when the branch has no open shift and no unfinished order
// up to that date. A closed day keeps a copy of its Z-report and takes no new orders until it is reopened.

[RequirePermission(Permissions.DayClose)]
public sealed record GetDayCloseQuery(Guid BranchId, DateOnly? Date) : IRequest<DayCloseDto>;

[RequirePermission(Permissions.DayClose)]
public sealed record CloseDayCommand(Guid BranchId, DateOnly Date) : IRequest<DayCloseDto>;

[RequirePermission(Permissions.DayReopen)]
public sealed record ReopenDayCommand(ReopenDayRequest Request) : IRequest<DayCloseDto>;

[RequirePermission(Permissions.SettingsManage)]
public sealed record SetDayCutoffCommand(int Hour) : IRequest<bool>;

internal sealed class ReopenDayValidator : AbstractValidator<ReopenDayCommand>
{
    public ReopenDayValidator() =>
        RuleFor(x => x.Request.Reason).NotEmpty().WithMessage("Enter the reason.").MaximumLength(500);
}

internal sealed class SetDayCutoffValidator : AbstractValidator<SetDayCutoffCommand>
{
    public SetDayCutoffValidator() =>
        RuleFor(x => x.Hour).InclusiveBetween(0, 11).WithMessage("Choose an hour from 0 to 11.");
}

internal static class DayReader
{
    public static async Task<(ReportDto Report, ZTotals Totals)> BuildAsync(
        IApplicationDbContext db, Guid tenantId, Guid branchId, DateOnly date, CancellationToken ct)
    {
        var places = await BillingRules.PlacesAsync(db, tenantId, ct);

        var currency = await db.Tenants.AsNoTracking()
            .Where(t => t.Id == tenantId).Select(t => t.CurrencyCode).FirstOrDefaultAsync(ct) ?? "PKR";

        var branch = await db.Set<Branch>().AsNoTracking()
            .Where(b => b.Id == branchId).Select(b => b.Name).FirstOrDefaultAsync(ct) ?? "Branch";

        var sold = ReportScope.SoldInvoices(db, branchId, date, date);

        var invoices = await sold
            .Select(i => new ZInvoice(i.SubTotal, i.DiscountAmount, i.ServiceCharge, i.DeliveryCharge, i.TaxAmount, i.RoundOff, i.TotalAmount))
            .ToListAsync(ct);

        var ids = sold.Select(i => (Guid?)i.Id);

        var paymentRows = await db.Set<Payment>().AsNoTracking()
            .Where(p => ids.Contains(p.InvoiceId) && p.Status == PaymentStatus.Completed)
            .Select(p => new { p.PaymentMethod.Name, p.PaymentMethod.MethodType, p.Amount })
            .ToListAsync(ct);

        var payments = paymentRows.Select(p => new ZPayment(p.Name, KindOf(p.MethodType), p.Amount)).ToList();

        var shiftRows = await db.Set<Shift>().AsNoTracking()
            .Where(s => s.BranchId == branchId && s.BusinessDate == date)
            .ToListAsync(ct);

        var shifts = new List<ZShift>();

        foreach (var shift in shiftRows)
        {
            var cash = await CashRules.ReadAsync(db, shift.Id, ct);
            var expected = cash.Expected(shift.OpeningCash);

            // An open shift has not been counted yet; it shows no difference in the preview.
            shifts.Add(new ZShift(shift.OpeningCash, cash.CashSales, cash.CashIn, cash.CashOut, expected, shift.ClosingCash ?? expected));
        }

        var totals = ZReportMath.Build(invoices, payments, shifts);

        var report = new ReportDto(
            "z-report", "Z-report", date, date, branch, currency, places,
            [ReportTables.Col("Item", ReportTables.Text), ReportTables.Col("Count", ReportTables.Count, total: false), ReportTables.Col("Amount", ReportTables.Money, total: false)],
            totals.Rows, null,
            new ReportCheckDto(
                "payments equal the invoices of the day", totals.Paid, totals.Sales,
                Math.Round(totals.Paid, places) == Math.Round(totals.Sales, places)),
            shifts.Count > 0
                ? ["The cash drawer part covers the shifts opened on this business day."]
                : ["No shift on this day, so the cash drawer was not tracked."]);

        return (report, totals);
    }

    private static string KindOf(PaymentMethodMethodType type) => type switch
    {
        PaymentMethodMethodType.Cash => "Cash",
        PaymentMethodMethodType.Card => "Card",
        PaymentMethodMethodType.Online or PaymentMethodMethodType.Wallet => "Online",
        _ => "Other",
    };

    public static async Task<List<string>> BlockersAsync(
        IApplicationDbContext db, Guid branchId, DateOnly date, DateOnly today, CancellationToken ct)
    {
        var blockers = new List<string>();

        if (date > today)
        {
            blockers.Add("This day has not started yet.");
        }

        var shifts = await db.Set<Shift>().CountAsync(
            s => s.BranchId == branchId && s.BusinessDate <= date && s.Status == ShiftStatus.Open, ct);

        if (shifts > 0)
        {
            blockers.Add($"Open shifts: {shifts}. Close them first.");
        }

        var orders = db.Set<Order>().AsNoTracking().Where(o =>
            o.BranchId == branchId && o.BusinessDate <= date
            && o.Status != OrderStatus.Completed && o.Status != OrderStatus.Cancelled);

        var count = await orders.CountAsync(ct);

        if (count > 0)
        {
            var numbers = await orders.OrderBy(o => o.OrderNumber).Select(o => o.OrderNumber).Take(5).ToListAsync(ct);
            blockers.Add($"Unfinished orders: {count} ({string.Join(", ", numbers)}). Take payment or cancel them.");
        }

        return blockers;
    }

    public static async Task<DayCloseDto> ReadAsync(
        IApplicationDbContext db, SettingStore settings, Guid tenantId, Guid branchId, DateOnly? requested, DateTime now, CancellationToken ct)
    {
        var today = await OrderRules.BusinessDateAsync(db, tenantId, now, ct);
        var date = requested ?? today;

        var values = await settings.GetAsync(null, [SettingKeys.DayCutoffHour], ct);
        var cutoff = values.TryGetValue(SettingKeys.DayCutoffHour, out var text)
            && int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var hour) ? hour : 0;

        var closing = await db.Set<DayClosing>().AsNoTracking()
            .FirstOrDefaultAsync(d => d.BranchId == branchId && d.BusinessDate == date, ct);

        if (closing is { Status: DayClosingStatus.Closed, SnapshotJson: { } json })
        {
            var saved = JsonSerializer.Deserialize<ReportDto>(json)
                ?? throw new RequestRejectedException("z_report_unreadable", "The saved Z-report could not be read.");

            return new DayCloseDto(date, today, "Closed", closing.ZReportNumber, cutoff, [], saved);
        }

        var (report, _) = await BuildAsync(db, tenantId, branchId, date, ct);
        var blockers = await BlockersAsync(db, branchId, date, today, ct);

        return new DayCloseDto(
            date, today, closing is null ? "NotClosed" : "Reopened", closing?.ZReportNumber, cutoff, blockers, report);
    }
}

internal sealed class GetDayCloseHandler(IApplicationDbContext db, ICurrentUser current, IClock clock, SettingStore settings)
    : IRequestHandler<GetDayCloseQuery, DayCloseDto>
{
    public Task<DayCloseDto> HandleAsync(GetDayCloseQuery request, CancellationToken ct) =>
        DayReader.ReadAsync(db, settings, current.TenantId ?? Guid.Empty, request.BranchId, request.Date, clock.UtcNow, ct);
}

internal sealed class CloseDayHandler(
    IApplicationDbContext db,
    ICurrentUser current,
    IClock clock,
    SettingStore settings,
    NumberSequenceService numbers,
    AuditTrail audit) : IRequestHandler<CloseDayCommand, DayCloseDto>
{
    public async Task<DayCloseDto> HandleAsync(CloseDayCommand request, CancellationToken ct)
    {
        var userId = current.UserId ?? throw new UnauthorizedException("unauthenticated", "Please sign in to continue.");
        var tenantId = current.TenantId ?? throw new RequestRejectedException("no_tenant", "A day belongs to a business.");
        var now = clock.UtcNow;
        var today = await OrderRules.BusinessDateAsync(db, tenantId, now, ct);

        var closing = await db.Set<DayClosing>()
            .FirstOrDefaultAsync(d => d.BranchId == request.BranchId && d.BusinessDate == request.Date, ct);

        if (closing is { Status: DayClosingStatus.Closed })
        {
            throw CashRules.DayClosed();
        }

        var blockers = await DayReader.BlockersAsync(db, request.BranchId, request.Date, today, ct);

        if (blockers.Count > 0)
        {
            throw new RequestRejectedException("day_blocked", string.Join(" ", blockers));
        }

        var (report, totals) = await DayReader.BuildAsync(db, tenantId, request.BranchId, request.Date, ct);

        if (!report.Check.Matches)
        {
            throw new RequestRejectedException("z_report_mismatch", "Payments do not equal the invoices. The day was not closed.");
        }

        if (closing is null)
        {
            closing = new DayClosing
            {
                TenantId = tenantId,
                BranchId = request.BranchId,
                BusinessDate = request.Date,
                ZReportNumber = await numbers.NextAsync(request.BranchId, DocumentKinds.ZReport, ct),
            };
            db.Set<DayClosing>().Add(closing);
        }

        closing.TotalSales = totals.Sales;
        closing.TotalTax = totals.Tax;
        closing.TotalDiscount = totals.Discount;
        closing.TotalCash = totals.Cash;
        closing.TotalCard = totals.Card;
        closing.TotalOnline = totals.Online;
        closing.ClosedBy = userId;
        closing.ClosedAt = now;
        closing.Status = DayClosingStatus.Closed;
        closing.SnapshotJson = JsonSerializer.Serialize(report with { Title = "Z-report " + closing.ZReportNumber });

        audit.Add(
            "day.closed", "DayClosing", closing.Id,
            newValues: new { closing.BusinessDate, closing.ZReportNumber, closing.TotalSales }, branchId: request.BranchId);

        if (await OrderLoader.TrySaveAsync(db, ct) is not null)
        {
            throw CashRules.Changed();
        }

        return await DayReader.ReadAsync(db, settings, tenantId, request.BranchId, request.Date, now, ct);
    }
}

internal sealed class ReopenDayHandler(
    IApplicationDbContext db, ICurrentUser current, IClock clock, SettingStore settings, AuditTrail audit)
    : IRequestHandler<ReopenDayCommand, DayCloseDto>
{
    public async Task<DayCloseDto> HandleAsync(ReopenDayCommand command, CancellationToken ct)
    {
        var request = command.Request;

        var closing = await db.Set<DayClosing>().FirstOrDefaultAsync(
                d => d.BranchId == request.BranchId && d.BusinessDate == request.BusinessDate && d.Status == DayClosingStatus.Closed, ct)
            ?? throw new RequestRejectedException("day_not_closed", "This day is not closed.");

        closing.Status = DayClosingStatus.Reopened;
        audit.Add(
            "day.reopened", "DayClosing", closing.Id,
            newValues: new { closing.BusinessDate, closing.ZReportNumber, Reason = request.Reason.Trim() }, branchId: request.BranchId);

        if (await OrderLoader.TrySaveAsync(db, ct) is not null)
        {
            throw CashRules.Changed();
        }

        return await DayReader.ReadAsync(
            db, settings, current.TenantId ?? Guid.Empty, request.BranchId, request.BusinessDate, clock.UtcNow, ct);
    }
}

internal sealed class SetDayCutoffHandler(IApplicationDbContext db, ICurrentUser current, SettingStore settings, AuditTrail audit)
    : IRequestHandler<SetDayCutoffCommand, bool>
{
    public async Task<bool> HandleAsync(SetDayCutoffCommand request, CancellationToken ct)
    {
        var tenantId = current.TenantId ?? throw new RequestRejectedException("no_tenant", "This belongs to a business.");

        await settings.SetAsync(
            tenantId, null, SettingKeys.BusinessGroup, SettingKeys.DayCutoffHour,
            request.Hour.ToString(CultureInfo.InvariantCulture), "int", ct);

        audit.Add("business.day_cutoff.updated", "Tenant", tenantId, newValues: new { request.Hour });
        await db.SaveChangesAsync(ct);
        return true;
    }
}

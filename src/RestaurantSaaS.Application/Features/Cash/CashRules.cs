using Microsoft.EntityFrameworkCore;
using RestaurantSaaS.Application.Abstractions;
using RestaurantSaaS.Application.Common.Exceptions;
using RestaurantSaaS.Application.Features.Audit;
using RestaurantSaaS.Application.Features.Orders;
using RestaurantSaaS.Application.Features.Settings;
using RestaurantSaaS.Domain.Entities;
using RestaurantSaaS.Domain.Enums;

namespace RestaurantSaaS.Application.Features.Cash;

internal sealed record ShiftCash(decimal Sales, decimal CashSales, decimal CashIn, decimal CashOut)
{
    public decimal Expected(decimal opening) => opening + CashSales + CashIn - CashOut;
}

internal static class CashRules
{
    public static RequestRejectedException Changed() =>
        new("shift_changed", "The shift was changed at the same time. Please open the screen again and retry.");

    public static Task<Shift?> OpenShiftOfAsync(IApplicationDbContext db, Guid branchId, Guid userId, CancellationToken ct) =>
        db.Set<Shift>().FirstOrDefaultAsync(s => s.BranchId == branchId && s.CashierId == userId && s.Status == ShiftStatus.Open, ct);

    public static Task<bool> IsDayClosedAsync(IApplicationDbContext db, Guid branchId, DateOnly date, CancellationToken ct) =>
        db.Set<DayClosing>().AnyAsync(d => d.BranchId == branchId && d.BusinessDate == date && d.Status == DayClosingStatus.Closed, ct);

    /// <summary>Shifts are on unless the business turned them off.</summary>
    public static async Task<bool> UsesShiftsAsync(IApplicationDbContext db, Guid tenantId, CancellationToken ct)
    {
        var value = await db.Set<Setting>().AsNoTracking()
            .Where(s => s.TenantId == tenantId && s.BranchId == null && s.Key == SettingKeys.UseShifts)
            .Select(s => s.Value)
            .FirstOrDefaultAsync(ct);

        return !string.Equals(value, "false", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Adds a new open shift for the cashier. The caller saves.</summary>
    public static async Task<Shift> AddShiftAsync(
        IApplicationDbContext db, NumberSequenceService numbers, AuditTrail audit,
        Guid tenantId, Guid branchId, Guid userId, DateTime now, decimal openingCash, Guid? clientRequestId, string? notes, CancellationToken ct)
    {
        var date = await OrderRules.BusinessDateAsync(db, tenantId, now, ct);

        if (await IsDayClosedAsync(db, branchId, date, ct))
        {
            throw DayClosed();
        }

        var shift = new Shift
        {
            TenantId = tenantId,
            BranchId = branchId,
            ShiftNumber = await numbers.NextAsync(branchId, DocumentKinds.Shift, ct),
            ClientRequestId = clientRequestId,
            CashierId = userId,
            BusinessDate = date,
            OpenedAt = now,
            OpeningCash = openingCash,
            ExpectedCash = openingCash,
            Status = ShiftStatus.Open,
            Notes = notes,
        };

        db.Set<Shift>().Add(shift);
        audit.Add("shift.opened", "Shift", shift.Id, newValues: new { shift.ShiftNumber, shift.OpeningCash }, branchId: branchId);
        return shift;
    }

    public static RequestRejectedException DayClosed() =>
        new("day_closed", "The day is already closed. Ask the owner to reopen it.");

    /// <summary>The money of a shift, always worked out from the saved rows.</summary>
    public static async Task<ShiftCash> ReadAsync(IApplicationDbContext db, Guid shiftId, CancellationToken ct)
    {
        var payments = await db.Set<Payment>().AsNoTracking()
            .Where(p => p.ShiftId == shiftId && p.Status == PaymentStatus.Completed)
            .Select(p => new { p.Amount, p.PaymentMethod.MethodType })
            .ToListAsync(ct);

        var movements = await db.Set<CashMovement>().AsNoTracking()
            .Where(m => m.ShiftId == shiftId)
            .Select(m => new { m.MovementType, m.Amount })
            .ToListAsync(ct);

        return new ShiftCash(
            payments.Sum(p => p.Amount),
            payments.Where(p => p.MethodType == PaymentMethodMethodType.Cash).Sum(p => p.Amount),
            movements.Where(m => m.MovementType == CashMovementMovementType.CashIn).Sum(m => m.Amount),
            movements.Where(m => m.MovementType == CashMovementMovementType.CashOut).Sum(m => m.Amount));
    }

    public static void LogDrawer(IApplicationDbContext db, Shift shift, Guid userId, DateTime now, CashDrawerReason reason) =>
        db.Set<CashDrawerLog>().Add(new CashDrawerLog
        {
            TenantId = shift.TenantId,
            BranchId = shift.BranchId,
            ShiftId = shift.Id,
            OpenedBy = userId,
            OpenedAt = now,
            Reason = reason,
        });
}

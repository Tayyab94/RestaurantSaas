using RestaurantSaaS.Contracts.Dtos;

namespace RestaurantSaaS.Contracts.Services;

/// <summary>M15: cashier shifts, cash in and out, Z-report and day closing.</summary>
public interface IShiftService
{
    Task<ShiftOverviewDto> GetOverviewAsync(Guid branchId, CancellationToken ct = default);

    Task SetUseShiftsAsync(bool enabled, CancellationToken ct = default);

    Task OpenAsync(OpenShiftRequest request, CancellationToken ct = default);

    Task AddCashMovementAsync(CashMovementRequest request, CancellationToken ct = default);

    /// <summary>Closes the signed-in user's own shift.</summary>
    Task<ShiftDto> CloseAsync(CloseShiftRequest request, CancellationToken ct = default);

    /// <summary>Closes the shift of another cashier (needs the day close permission).</summary>
    Task<ShiftDto> CloseForCashierAsync(CloseShiftRequest request, CancellationToken ct = default);

    /// <summary>A null date means the current business day.</summary>
    Task<DayCloseDto> GetDayAsync(Guid branchId, DateOnly? date, CancellationToken ct = default);

    Task<DayCloseDto> CloseDayAsync(Guid branchId, DateOnly date, CancellationToken ct = default);

    Task<DayCloseDto> ReopenDayAsync(ReopenDayRequest request, CancellationToken ct = default);

    Task SetCutoffHourAsync(int hour, CancellationToken ct = default);
}

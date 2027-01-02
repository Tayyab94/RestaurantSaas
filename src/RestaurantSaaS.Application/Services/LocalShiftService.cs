using RestaurantSaaS.Application.Features.Cash;
using RestaurantSaaS.Contracts.Dtos;
using RestaurantSaaS.Contracts.Services;

namespace RestaurantSaaS.Application.Services;

internal sealed class LocalShiftService(LocalExecutor executor) : IShiftService
{
    public Task<ShiftOverviewDto> GetOverviewAsync(Guid branchId, CancellationToken ct = default) =>
        executor.SendAsync(new GetShiftOverviewQuery(branchId), ct);

    public async Task SetUseShiftsAsync(bool enabled, CancellationToken ct = default) =>
        await executor.SendAsync(new SetUseShiftsCommand(enabled), ct);

    public async Task OpenAsync(OpenShiftRequest request, CancellationToken ct = default) =>
        await executor.SendAsync(new OpenShiftCommand(request), ct);

    public async Task AddCashMovementAsync(CashMovementRequest request, CancellationToken ct = default) =>
        await executor.SendAsync(new AddCashMovementCommand(request), ct);

    public Task<ShiftDto> CloseAsync(CloseShiftRequest request, CancellationToken ct = default) =>
        executor.SendAsync(new CloseShiftCommand(request), ct);

    public Task<ShiftDto> CloseForCashierAsync(CloseShiftRequest request, CancellationToken ct = default) =>
        executor.SendAsync(new CloseCashierShiftCommand(request), ct);

    public Task<DayCloseDto> GetDayAsync(Guid branchId, DateOnly? date, CancellationToken ct = default) =>
        executor.SendAsync(new GetDayCloseQuery(branchId, date), ct);

    public Task<DayCloseDto> CloseDayAsync(Guid branchId, DateOnly date, CancellationToken ct = default) =>
        executor.SendAsync(new CloseDayCommand(branchId, date), ct);

    public Task<DayCloseDto> ReopenDayAsync(ReopenDayRequest request, CancellationToken ct = default) =>
        executor.SendAsync(new ReopenDayCommand(request), ct);

    public async Task SetCutoffHourAsync(int hour, CancellationToken ct = default) =>
        await executor.SendAsync(new SetDayCutoffCommand(hour), ct);
}

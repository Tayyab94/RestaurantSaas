using System.Globalization;
using RestaurantSaaS.Contracts.Dtos;
using RestaurantSaaS.Contracts.Services;

namespace RestaurantSaaS.Shared.UI.Services.Remote;

internal sealed class RemoteShiftService(RemoteApiClient api) : IShiftService
{
    private const string Root = "api/v1/cash";

    public Task<ShiftOverviewDto> GetOverviewAsync(Guid branchId, CancellationToken ct = default) =>
        api.GetAsync<ShiftOverviewDto>($"{Root}/shifts?branchId={branchId}", ct);

    public Task SetUseShiftsAsync(bool enabled, CancellationToken ct = default) =>
        api.PostAsync($"{Root}/use-shifts?enabled={(enabled ? "true" : "false")}", null, authenticated: true, ct);

    public Task OpenAsync(OpenShiftRequest request, CancellationToken ct = default) =>
        api.PostAsync($"{Root}/shifts", request, authenticated: true, ct);

    public Task AddCashMovementAsync(CashMovementRequest request, CancellationToken ct = default) =>
        api.PostAsync($"{Root}/movements", request, authenticated: true, ct);

    public Task<ShiftDto> CloseAsync(CloseShiftRequest request, CancellationToken ct = default) =>
        api.PostAsync<ShiftDto>($"{Root}/shifts/close", request, authenticated: true, ct);

    public Task<ShiftDto> CloseForCashierAsync(CloseShiftRequest request, CancellationToken ct = default) =>
        api.PostAsync<ShiftDto>($"{Root}/shifts/close-for-cashier", request, authenticated: true, ct);

    public Task<DayCloseDto> GetDayAsync(Guid branchId, DateOnly? date, CancellationToken ct = default) =>
        api.GetAsync<DayCloseDto>($"{Root}/day?branchId={branchId}{(date is { } d ? "&date=" + Iso(d) : string.Empty)}", ct);

    public Task<DayCloseDto> CloseDayAsync(Guid branchId, DateOnly date, CancellationToken ct = default) =>
        api.PostAsync<DayCloseDto>($"{Root}/day/close?branchId={branchId}&date={Iso(date)}", null, authenticated: true, ct);

    public Task<DayCloseDto> ReopenDayAsync(ReopenDayRequest request, CancellationToken ct = default) =>
        api.PostAsync<DayCloseDto>($"{Root}/day/reopen", request, authenticated: true, ct);

    public Task SetCutoffHourAsync(int hour, CancellationToken ct = default) =>
        api.PostAsync($"{Root}/day/cutoff?hour={hour.ToString(CultureInfo.InvariantCulture)}", null, authenticated: true, ct);

    private static string Iso(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}

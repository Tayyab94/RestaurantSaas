using RestaurantSaaS.Contracts.Dtos;
using RestaurantSaaS.Contracts.Services;

namespace RestaurantSaaS.Shared.UI.Services.Remote;

internal sealed class RemoteTableService(RemoteApiClient api) : ITableService
{
    private sealed record Created(Guid Id);

    public async Task<IReadOnlyList<FloorDto>> GetFloorsAsync(Guid? branchId, CancellationToken ct = default) =>
        await api.GetAsync<List<FloorDto>>(branchId is { } id ? $"api/v1/tables/floors?branchId={id}" : "api/v1/tables/floors", ct);

    public async Task<Guid> SaveFloorAsync(SaveFloorRequest request, CancellationToken ct = default) =>
        (await api.PostAsync<Created>("api/v1/tables/floors", request, authenticated: true, ct)).Id;

    public Task DeleteFloorAsync(Guid id, CancellationToken ct = default) =>
        api.DeleteAsync($"api/v1/tables/floors/{id}", ct);

    public async Task<IReadOnlyList<TableDto>> GetTablesAsync(Guid? branchId, CancellationToken ct = default) =>
        await api.GetAsync<List<TableDto>>(branchId is { } id ? $"api/v1/tables?branchId={id}" : "api/v1/tables", ct);

    public async Task<Guid> SaveTableAsync(SaveTableRequest request, CancellationToken ct = default) =>
        (await api.PostAsync<Created>("api/v1/tables", request, authenticated: true, ct)).Id;

    public Task<AddTablesResultDto> AddTablesAsync(AddTablesRequest request, CancellationToken ct = default) =>
        api.PostAsync<AddTablesResultDto>("api/v1/tables/bulk", request, authenticated: true, ct);

    public Task DeleteTableAsync(Guid id, CancellationToken ct = default) =>
        api.DeleteAsync($"api/v1/tables/{id}", ct);

    public Task<FloorMapDto> GetFloorMapAsync(Guid branchId, CancellationToken ct = default) =>
        api.GetAsync<FloorMapDto>($"api/v1/tables/map?branchId={branchId}", ct);

    public Task SetTableStatusAsync(Guid id, string status, bool isTest, CancellationToken ct = default) =>
        api.PutAsync($"api/v1/tables/{id}/status", new SetTableStatusRequest(status, isTest), ct);
}

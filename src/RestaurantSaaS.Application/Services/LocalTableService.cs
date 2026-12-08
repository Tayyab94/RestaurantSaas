using RestaurantSaaS.Application.Features.Tables;
using RestaurantSaaS.Contracts.Dtos;
using RestaurantSaaS.Contracts.Services;

namespace RestaurantSaaS.Application.Services;

internal sealed class LocalTableService(LocalExecutor executor) : ITableService
{
    public Task<IReadOnlyList<FloorDto>> GetFloorsAsync(Guid? branchId, CancellationToken ct = default) =>
        executor.SendAsync(new GetFloorsQuery(branchId), ct);

    public Task<Guid> SaveFloorAsync(SaveFloorRequest request, CancellationToken ct = default) =>
        executor.SendAsync(new SaveFloorCommand(request.Id, request.BranchId, request.Name, request.SortOrder, request.IsActive), ct);

    public async Task DeleteFloorAsync(Guid id, CancellationToken ct = default) =>
        await executor.SendAsync(new DeleteFloorCommand(id), ct);

    public Task<IReadOnlyList<TableDto>> GetTablesAsync(Guid? branchId, CancellationToken ct = default) =>
        executor.SendAsync(new GetTablesQuery(branchId), ct);

    public Task<Guid> SaveTableAsync(SaveTableRequest request, CancellationToken ct = default) =>
        executor.SendAsync(
            new SaveTableCommand(request.Id, request.BranchId, request.FloorId, request.TableNumber, request.Name, request.Capacity, request.Shape),
            ct);

    public Task<AddTablesResultDto> AddTablesAsync(AddTablesRequest request, CancellationToken ct = default) =>
        executor.SendAsync(
            new AddTablesCommand(request.BranchId, request.FloorId, request.Prefix, request.From, request.Count, request.Capacity, request.Shape),
            ct);

    public async Task DeleteTableAsync(Guid id, CancellationToken ct = default) =>
        await executor.SendAsync(new DeleteTableCommand(id), ct);

    public Task<FloorMapDto> GetFloorMapAsync(Guid branchId, CancellationToken ct = default) =>
        executor.SendAsync(new GetFloorMapQuery(branchId), ct);

    public async Task SetTableStatusAsync(Guid id, string status, bool isTest, CancellationToken ct = default) =>
        await executor.SendAsync(new SetTableStatusCommand(id, status, isTest), ct);
}

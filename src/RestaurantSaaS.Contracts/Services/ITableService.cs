using RestaurantSaaS.Contracts.Dtos;

namespace RestaurantSaaS.Contracts.Services;

/// <summary>Floors, tables and the floor map (M07).</summary>
public interface ITableService
{
    /// <summary>Floors of one branch, or of every branch when branchId is null.</summary>
    Task<IReadOnlyList<FloorDto>> GetFloorsAsync(Guid? branchId, CancellationToken ct = default);

    Task<Guid> SaveFloorAsync(SaveFloorRequest request, CancellationToken ct = default);

    /// <summary>Deletes a floor that has no tables.</summary>
    Task DeleteFloorAsync(Guid id, CancellationToken ct = default);

    /// <summary>Tables of one branch, or of every branch when branchId is null.</summary>
    Task<IReadOnlyList<TableDto>> GetTablesAsync(Guid? branchId, CancellationToken ct = default);

    Task<Guid> SaveTableAsync(SaveTableRequest request, CancellationToken ct = default);

    Task<AddTablesResultDto> AddTablesAsync(AddTablesRequest request, CancellationToken ct = default);

    /// <summary>Deletes a table that is Free and has no open order.</summary>
    Task DeleteTableAsync(Guid id, CancellationToken ct = default);

    Task<FloorMapDto> GetFloorMapAsync(Guid branchId, CancellationToken ct = default);

    /// <summary>
    /// By hand: Free or Reserved. As a test (isTest): Occupied or Billing too, only for checking colours before the
    /// order module exists. A table with an open order cannot be changed by hand.
    /// </summary>
    Task SetTableStatusAsync(Guid id, string status, bool isTest, CancellationToken ct = default);
}

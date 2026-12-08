namespace RestaurantSaaS.Contracts.Dtos;

// M07 Tables and Floors. Status is Free, Occupied, Reserved or Billing. Shape is Square, Round or Rectangle.

/// <summary>A floor of one branch. TableCount counts its tables.</summary>
public sealed record FloorDto(Guid Id, Guid BranchId, string Name, int SortOrder, bool IsActive, int TableCount);

/// <summary>Id null creates a floor. The branch of a saved floor cannot be changed.</summary>
public sealed record SaveFloorRequest(Guid? Id, Guid BranchId, string Name, int SortOrder, bool IsActive);

/// <summary>One table, for the management screen.</summary>
public sealed record TableDto(
    Guid Id,
    Guid BranchId,
    Guid FloorId,
    string FloorName,
    string TableNumber,
    string? Name,
    int Capacity,
    string Shape,
    string Status,
    Guid? CurrentOrderId);

/// <summary>Id null creates a table. The branch of a saved table cannot be changed.</summary>
public sealed record SaveTableRequest(
    Guid? Id,
    Guid BranchId,
    Guid FloorId,
    string TableNumber,
    string? Name,
    int Capacity,
    string Shape);

/// <summary>Creates tables Prefix+From ... Prefix+(From+Count-1). Numbers that already exist are skipped.</summary>
public sealed record AddTablesRequest(Guid BranchId, Guid FloorId, string? Prefix, int From, int Count, int Capacity, string Shape);

public sealed record AddTablesResultDto(int Created, int Skipped);

/// <summary>Status Free or Reserved by hand, or any status as a test (see SetTableStatusAsync).</summary>
public sealed record SetTableStatusRequest(string Status, bool IsTest);

/// <summary>One table on the floor map. GuestCount and OccupiedSinceUtc come from the open order, when there is one.</summary>
public sealed record FloorMapTableDto(
    Guid Id,
    string TableNumber,
    string? Name,
    int Capacity,
    string Shape,
    string Status,
    Guid? CurrentOrderId,
    int? GuestCount,
    DateTime? OccupiedSinceUtc);

public sealed record FloorMapFloorDto(Guid Id, string Name, IReadOnlyList<FloorMapTableDto> Tables);

/// <summary>The floor map of one branch (active floors only).</summary>
public sealed record FloorMapDto(Guid BranchId, IReadOnlyList<FloorMapFloorDto> Floors);

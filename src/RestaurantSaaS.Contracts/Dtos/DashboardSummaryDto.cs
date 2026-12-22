namespace RestaurantSaaS.Contracts.Dtos;

/// <summary>
/// Everything the dashboard needs in one call (M12: real numbers). Pending deliveries, cash in drawer and low stock
/// are not here: their modules (Delivery, Shifts, Inventory) are not built, so the screen shows N/A for them.
/// When ShowSales is false the user has no Report.View permission: the sales figures are left empty by the server.
/// </summary>
public sealed record DashboardSummaryDto(
    string Currency,
    int DecimalPlaces,
    DateOnly BusinessDate,
    bool ShowSales,
    decimal TodaySales,
    decimal YesterdaySales,
    int OpenOrders,
    int TablesOccupied,
    int TablesTotal,
    IReadOnlyList<SalesPointDto> SalesLast7Days,
    IReadOnlyList<OrderTypeShareDto> OrderTypeShare,
    IReadOnlyList<TopItemDto> TopItems,
    IReadOnlyList<RecentOrderDto> RecentOrders);

public sealed record SalesPointDto(DateOnly Date, decimal Amount);

public sealed record OrderTypeShareDto(string Name, int Count);

public sealed record TopItemDto(string Name, int Quantity, decimal Amount);

public sealed record RecentOrderDto(string Number, string Type, string Reference, decimal Total, string Status, DateTime At);

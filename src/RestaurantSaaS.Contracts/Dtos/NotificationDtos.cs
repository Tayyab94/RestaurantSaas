namespace RestaurantSaaS.Contracts.Dtos;

/// <summary>One notification of the signed-in user (M13). Type is the NotificationNotificationType name.</summary>
public sealed record NotificationDto(
    Guid Id,
    string Type,
    string Title,
    string Message,
    bool IsHigh,
    DateTime CreatedAtUtc,
    Guid? OrderId);

public sealed record KitchenTicketLineDto(decimal Quantity, string ItemName, string? VariantName, string? Modifiers, string? Notes);

public sealed record KitchenTicketDto(
    Guid Id,
    string TicketNumber,
    string OrderNumber,
    string OrderType,
    string? TableName,
    string WaiterName,
    int AgeMinutes,
    IReadOnlyList<KitchenTicketLineDto> Lines);

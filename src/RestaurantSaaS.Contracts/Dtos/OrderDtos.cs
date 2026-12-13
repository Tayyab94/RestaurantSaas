namespace RestaurantSaaS.Contracts.Dtos;

// M09 Order Taking.

// ----- What the item sheet needs (variants and add-ons of one item) -----

public sealed record PosVariantDto(Guid Id, string Name, decimal Price, bool IsDefault);

public sealed record PosModifierDto(Guid Id, string Name, string? NameUrdu, decimal Price, bool IsDefault);

public sealed record PosModifierGroupDto(
    Guid Id,
    string Name,
    int MinSelect,
    int MaxSelect,
    bool IsRequired,
    IReadOnlyList<PosModifierDto> Modifiers);

/// <summary>Everything the waiter must choose for one item: size and add-ons. The server prices the line again on save.</summary>
public sealed record PosItemDetailDto(
    Guid Id,
    string Name,
    string? NameUrdu,
    decimal BasePrice,
    bool IsOpenPrice,
    IReadOnlyList<PosVariantDto> Variants,
    IReadOnlyList<PosModifierGroupDto> ModifierGroups);

// ----- Reasons (void and cancel) -----

public sealed record OrderReasonDto(Guid Id, string Name, bool RequiresNote);

// ----- An order -----

public sealed record OrderTableDto(Guid Id, string TableNumber, string? Name);

public sealed record OrderLineModifierDto(Guid? ModifierId, string Name, decimal Price, int Quantity);

public sealed record OrderLineDto(
    Guid Id,
    Guid? MenuItemId,
    Guid? VariantId,
    string ItemName,
    string? VariantName,
    decimal UnitPrice,
    decimal Quantity,
    string? Notes,
    IReadOnlyList<OrderLineModifierDto> Modifiers,
    decimal DiscountAmount,
    decimal LineTotal,
    string Status,
    bool IsVoided,
    string? VoidReason,
    DateTime? SentToKitchenAt);

public sealed record OrderDiscountDto(
    Guid Id,
    Guid? OrderItemId,
    string DiscountType,
    decimal Value,
    decimal Amount,
    string? Reason);

public sealed record OrderDto(
    Guid Id,
    Guid BranchId,
    string OrderNumber,
    string OrderType,
    string Source,
    string Status,
    IReadOnlyList<OrderTableDto> Tables,
    int? GuestCount,
    int? TokenNumber,
    Guid? CustomerId,
    string? CustomerName,
    string? CustomerPhone,
    Guid WaiterId,
    string WaiterName,
    string? Notes,
    decimal SubTotal,
    decimal DiscountAmount,
    decimal ServiceCharge,
    decimal TaxAmount,
    decimal RoundOff,
    decimal TotalAmount,
    string CurrencyCode,
    IReadOnlyList<OrderLineDto> Lines,
    IReadOnlyList<OrderDiscountDto> Discounts,
    DateTime OpenedAt,
    DateTime? ConfirmedAt);

public sealed record OrderListItemDto(
    Guid Id,
    string OrderNumber,
    string OrderType,
    string Status,
    string? Tables,
    int? TokenNumber,
    string? CustomerName,
    string WaiterName,
    int ItemCount,
    decimal TotalAmount,
    DateTime OpenedAt);

// ----- Requests -----

public sealed record SaveOrderModifierRequest(Guid ModifierId, int Quantity);

/// <summary>One line that is not yet sent to the kitchen. An Id means "this existing line"; no Id means a new line.</summary>
public sealed record SaveOrderLineRequest(
    Guid? Id,
    Guid MenuItemId,
    Guid? VariantId,
    decimal Quantity,
    string? Notes,
    decimal? OpenPrice,
    IReadOnlyList<SaveOrderModifierRequest>? Modifiers);

/// <summary>
/// Creates or updates an order. Lines is the full list of lines that are NOT yet sent to the kitchen:
/// an unsent line that is missing from the list is removed. Lines already sent are never touched here.
/// </summary>
public sealed record SaveOrderRequest(
    Guid? OrderId,
    Guid BranchId,
    string OrderType,
    string Source,
    IReadOnlyList<Guid>? TableIds,
    int? GuestCount,
    Guid? CustomerId,
    string? CustomerName,
    string? CustomerPhone,
    string? Notes,
    Guid? ClientRequestId,
    IReadOnlyList<SaveOrderLineRequest> Lines);

/// <summary>DiscountType is Percent or Amount. A Value of 0 removes the discount. ApprovalId comes from a manager PIN approval.</summary>
public sealed record ApplyDiscountRequest(
    Guid OrderId,
    Guid? OrderItemId,
    string DiscountType,
    decimal Value,
    string? Reason,
    Guid? ApprovalId);

public sealed record VoidOrderItemRequest(
    Guid OrderId,
    Guid OrderItemId,
    Guid? ReasonId,
    string? Note,
    Guid? ApprovalId);

public sealed record CancelOrderRequest(
    Guid OrderId,
    Guid? ReasonId,
    string? Note,
    Guid? ApprovalId);

public sealed record SendToKitchenResultDto(OrderDto Order, IReadOnlyList<string> TicketNumbers, int ItemsSent);

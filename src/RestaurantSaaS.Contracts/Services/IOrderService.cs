using RestaurantSaaS.Contracts.Dtos;

namespace RestaurantSaaS.Contracts.Services;

/// <summary>Taking orders (M09): create and change an order, send it to the kitchen, hold, discount, void and cancel.</summary>
public interface IOrderService
{
    Task<OrderDto> GetAsync(Guid id, CancellationToken ct = default);

    /// <summary>Orders that are not finished, for one branch. Status can be Open, Held or empty (all open).</summary>
    Task<IReadOnlyList<OrderListItemDto>> GetOpenOrdersAsync(Guid branchId, string? status, string? search, CancellationToken ct = default);

    /// <summary>Sizes and add-ons of one item, for the item sheet.</summary>
    Task<PosItemDetailDto> GetItemDetailAsync(Guid menuItemId, CancellationToken ct = default);

    /// <summary>Void or Cancel reasons.</summary>
    Task<IReadOnlyList<OrderReasonDto>> GetReasonsAsync(string type, CancellationToken ct = default);

    Task<OrderDto> SaveAsync(SaveOrderRequest request, CancellationToken ct = default);

    Task<SendToKitchenResultDto> SendToKitchenAsync(Guid orderId, CancellationToken ct = default);

    Task<OrderDto> HoldAsync(Guid orderId, CancellationToken ct = default);

    Task<OrderDto> ResumeAsync(Guid orderId, CancellationToken ct = default);

    Task<OrderDto> ApplyDiscountAsync(ApplyDiscountRequest request, CancellationToken ct = default);

    Task<OrderDto> VoidItemAsync(VoidOrderItemRequest request, CancellationToken ct = default);

    Task CancelAsync(CancelOrderRequest request, CancellationToken ct = default);
}

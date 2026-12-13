using RestaurantSaaS.Application.Features.Orders;
using RestaurantSaaS.Contracts.Dtos;
using RestaurantSaaS.Contracts.Services;

namespace RestaurantSaaS.Application.Services;

internal sealed class LocalOrderService(LocalExecutor executor) : IOrderService
{
    public Task<OrderDto> GetAsync(Guid id, CancellationToken ct = default) =>
        executor.SendAsync(new GetOrderQuery(id), ct);

    public Task<IReadOnlyList<OrderListItemDto>> GetOpenOrdersAsync(Guid branchId, string? status, string? search, CancellationToken ct = default) =>
        executor.SendAsync(new GetOpenOrdersQuery(branchId, status, search), ct);

    public Task<PosItemDetailDto> GetItemDetailAsync(Guid menuItemId, CancellationToken ct = default) =>
        executor.SendAsync(new GetPosItemDetailQuery(menuItemId), ct);

    public Task<IReadOnlyList<OrderReasonDto>> GetReasonsAsync(string type, CancellationToken ct = default) =>
        executor.SendAsync(new GetOrderReasonsQuery(type), ct);

    public Task<OrderDto> SaveAsync(SaveOrderRequest request, CancellationToken ct = default) =>
        executor.SendAsync(new SaveOrderCommand(request), ct);

    public Task<SendToKitchenResultDto> SendToKitchenAsync(Guid orderId, CancellationToken ct = default) =>
        executor.SendAsync(new SendToKitchenCommand(orderId), ct);

    public Task<OrderDto> HoldAsync(Guid orderId, CancellationToken ct = default) =>
        executor.SendAsync(new HoldOrderCommand(orderId), ct);

    public Task<OrderDto> ResumeAsync(Guid orderId, CancellationToken ct = default) =>
        executor.SendAsync(new ResumeOrderCommand(orderId), ct);

    public Task<OrderDto> ApplyDiscountAsync(ApplyDiscountRequest request, CancellationToken ct = default) =>
        executor.SendAsync(new ApplyDiscountCommand(request), ct);

    public Task<OrderDto> VoidItemAsync(VoidOrderItemRequest request, CancellationToken ct = default) =>
        executor.SendAsync(new VoidOrderItemCommand(request), ct);

    public async Task CancelAsync(CancelOrderRequest request, CancellationToken ct = default) =>
        await executor.SendAsync(new CancelOrderCommand(request), ct);
}

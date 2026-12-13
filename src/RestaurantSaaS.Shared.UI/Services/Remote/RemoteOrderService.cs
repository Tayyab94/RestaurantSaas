using RestaurantSaaS.Contracts.Dtos;
using RestaurantSaaS.Contracts.Services;

namespace RestaurantSaaS.Shared.UI.Services.Remote;

internal sealed class RemoteOrderService(RemoteApiClient api) : IOrderService
{
    public Task<OrderDto> GetAsync(Guid id, CancellationToken ct = default) =>
        api.GetAsync<OrderDto>($"api/v1/orders/{id}", ct);

    public async Task<IReadOnlyList<OrderListItemDto>> GetOpenOrdersAsync(Guid branchId, string? status, string? search, CancellationToken ct = default)
    {
        var query = $"branchId={branchId}";

        if (!string.IsNullOrWhiteSpace(status))
        {
            query += $"&status={Uri.EscapeDataString(status)}";
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            query += $"&search={Uri.EscapeDataString(search)}";
        }

        return await api.GetAsync<List<OrderListItemDto>>($"api/v1/orders/open?{query}", ct);
    }

    public Task<PosItemDetailDto> GetItemDetailAsync(Guid menuItemId, CancellationToken ct = default) =>
        api.GetAsync<PosItemDetailDto>($"api/v1/orders/items/{menuItemId}", ct);

    public async Task<IReadOnlyList<OrderReasonDto>> GetReasonsAsync(string type, CancellationToken ct = default) =>
        await api.GetAsync<List<OrderReasonDto>>($"api/v1/orders/reasons?type={Uri.EscapeDataString(type)}", ct);

    public Task<OrderDto> SaveAsync(SaveOrderRequest request, CancellationToken ct = default) =>
        api.PostAsync<OrderDto>("api/v1/orders", request, authenticated: true, ct);

    public Task<SendToKitchenResultDto> SendToKitchenAsync(Guid orderId, CancellationToken ct = default) =>
        api.PostAsync<SendToKitchenResultDto>($"api/v1/orders/{orderId}/send", null, authenticated: true, ct);

    public Task<OrderDto> HoldAsync(Guid orderId, CancellationToken ct = default) =>
        api.PostAsync<OrderDto>($"api/v1/orders/{orderId}/hold", null, authenticated: true, ct);

    public Task<OrderDto> ResumeAsync(Guid orderId, CancellationToken ct = default) =>
        api.PostAsync<OrderDto>($"api/v1/orders/{orderId}/resume", null, authenticated: true, ct);

    public Task<OrderDto> ApplyDiscountAsync(ApplyDiscountRequest request, CancellationToken ct = default) =>
        api.PostAsync<OrderDto>("api/v1/orders/discount", request, authenticated: true, ct);

    public Task<OrderDto> VoidItemAsync(VoidOrderItemRequest request, CancellationToken ct = default) =>
        api.PostAsync<OrderDto>("api/v1/orders/void-item", request, authenticated: true, ct);

    public Task CancelAsync(CancelOrderRequest request, CancellationToken ct = default) =>
        api.PostAsync("api/v1/orders/cancel", request, authenticated: true, ct);
}

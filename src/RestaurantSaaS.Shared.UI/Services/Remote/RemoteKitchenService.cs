using RestaurantSaaS.Contracts.Dtos;
using RestaurantSaaS.Contracts.Services;

namespace RestaurantSaaS.Shared.UI.Services.Remote;

internal sealed class RemoteKitchenService(RemoteApiClient api) : IKitchenService
{
    public async Task<IReadOnlyList<KitchenTicketDto>> GetOpenTicketsAsync(Guid branchId, CancellationToken ct = default) =>
        await api.GetAsync<List<KitchenTicketDto>>($"api/v1/kitchen/tickets?branchId={branchId}", ct);

    public Task MarkReadyAsync(Guid ticketId, CancellationToken ct = default) =>
        api.PostAsync($"api/v1/kitchen/tickets/{ticketId}/ready", null, authenticated: true, ct);
}

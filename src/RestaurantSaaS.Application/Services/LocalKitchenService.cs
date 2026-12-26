using RestaurantSaaS.Application.Features.Kitchen;
using RestaurantSaaS.Contracts.Dtos;
using RestaurantSaaS.Contracts.Services;

namespace RestaurantSaaS.Application.Services;

internal sealed class LocalKitchenService(LocalExecutor executor) : IKitchenService
{
    public Task<IReadOnlyList<KitchenTicketDto>> GetOpenTicketsAsync(Guid branchId, CancellationToken ct = default) =>
        executor.SendAsync(new GetKitchenTicketsQuery(branchId), ct);

    public async Task MarkReadyAsync(Guid ticketId, CancellationToken ct = default) =>
        await executor.SendAsync(new MarkTicketReadyCommand(ticketId), ct);
}

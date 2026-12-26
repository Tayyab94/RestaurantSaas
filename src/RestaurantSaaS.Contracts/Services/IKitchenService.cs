using RestaurantSaaS.Contracts.Dtos;

namespace RestaurantSaaS.Contracts.Services;

/// <summary>The small kitchen list of M13. M14 grows it into the kitchen display.</summary>
public interface IKitchenService
{
    Task<IReadOnlyList<KitchenTicketDto>> GetOpenTicketsAsync(Guid branchId, CancellationToken ct = default);

    Task MarkReadyAsync(Guid ticketId, CancellationToken ct = default);
}

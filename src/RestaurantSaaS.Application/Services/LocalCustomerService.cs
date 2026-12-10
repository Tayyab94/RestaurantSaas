using RestaurantSaaS.Application.Features.Customers;
using RestaurantSaaS.Contracts.Dtos;
using RestaurantSaaS.Contracts.Paging;
using RestaurantSaaS.Contracts.Services;

namespace RestaurantSaaS.Application.Services;

internal sealed class LocalCustomerService(LocalExecutor executor) : ICustomerService
{
    public Task<PagedResult<CustomerListItemDto>> GetPageAsync(PageRequest request, Guid? groupId, string? status, CancellationToken ct = default) =>
        executor.SendAsync(new GetCustomersPageQuery(request, groupId, status), ct);

    public Task<CustomerDto> GetAsync(Guid id, CancellationToken ct = default) =>
        executor.SendAsync(new GetCustomerQuery(id), ct);

    public Task<IReadOnlyList<CustomerLookupDto>> LookupAsync(string term, int max = 10, CancellationToken ct = default) =>
        executor.SendAsync(new LookupCustomersQuery(term, max), ct);

    public Task<Guid> SaveAsync(SaveCustomerRequest request, CancellationToken ct = default) =>
        executor.SendAsync(
            new SaveCustomerCommand(
                request.Id, request.Name, request.Phone, request.Phone2, request.Email, request.GroupId,
                request.Birthday, request.Notes, request.IsBlocked, request.Addresses),
            ct);

    public async Task SetBlockedAsync(Guid id, bool isBlocked, CancellationToken ct = default) =>
        await executor.SendAsync(new SetCustomerBlockedCommand(id, isBlocked), ct);

    public async Task DeleteAsync(Guid id, CancellationToken ct = default) =>
        await executor.SendAsync(new DeleteCustomerCommand(id), ct);

    public Task<IReadOnlyList<CustomerGroupDto>> GetGroupsAsync(CancellationToken ct = default) =>
        executor.SendAsync(new GetCustomerGroupsQuery(), ct);

    public Task<Guid> SaveGroupAsync(SaveCustomerGroupRequest request, CancellationToken ct = default) =>
        executor.SendAsync(new SaveCustomerGroupCommand(request.Id, request.Name, request.DiscountPercent, request.CreditAllowed), ct);

    public async Task DeleteGroupAsync(Guid id, CancellationToken ct = default) =>
        await executor.SendAsync(new DeleteCustomerGroupCommand(id), ct);
}

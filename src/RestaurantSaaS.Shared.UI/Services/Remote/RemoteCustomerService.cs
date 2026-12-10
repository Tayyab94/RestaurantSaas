using RestaurantSaaS.Contracts.Dtos;
using RestaurantSaaS.Contracts.Paging;
using RestaurantSaaS.Contracts.Services;

namespace RestaurantSaaS.Shared.UI.Services.Remote;

internal sealed class RemoteCustomerService(RemoteApiClient api) : ICustomerService
{
    private sealed record Created(Guid Id);

    public Task<PagedResult<CustomerListItemDto>> GetPageAsync(PageRequest request, Guid? groupId, string? status, CancellationToken ct = default)
    {
        var query = RemoteQuery.For(request);

        if (groupId is { } id)
        {
            query += $"&groupId={id}";
        }

        if (!string.IsNullOrWhiteSpace(status))
        {
            query += $"&status={Uri.EscapeDataString(status)}";
        }

        return api.GetAsync<PagedResult<CustomerListItemDto>>($"api/v1/customers?{query}", ct);
    }

    public Task<CustomerDto> GetAsync(Guid id, CancellationToken ct = default) =>
        api.GetAsync<CustomerDto>($"api/v1/customers/{id}", ct);

    public async Task<IReadOnlyList<CustomerLookupDto>> LookupAsync(string term, int max = 10, CancellationToken ct = default) =>
        await api.GetAsync<List<CustomerLookupDto>>($"api/v1/customers/lookup?term={Uri.EscapeDataString(term)}&max={max}", ct);

    public async Task<Guid> SaveAsync(SaveCustomerRequest request, CancellationToken ct = default) =>
        (await api.PostAsync<Created>("api/v1/customers", request, authenticated: true, ct)).Id;

    public Task SetBlockedAsync(Guid id, bool isBlocked, CancellationToken ct = default) =>
        api.PutAsync($"api/v1/customers/{id}/blocked", new SetCustomerBlockedRequest(isBlocked), ct);

    public Task DeleteAsync(Guid id, CancellationToken ct = default) =>
        api.DeleteAsync($"api/v1/customers/{id}", ct);

    public async Task<IReadOnlyList<CustomerGroupDto>> GetGroupsAsync(CancellationToken ct = default) =>
        await api.GetAsync<List<CustomerGroupDto>>("api/v1/customers/groups", ct);

    public async Task<Guid> SaveGroupAsync(SaveCustomerGroupRequest request, CancellationToken ct = default) =>
        (await api.PostAsync<Created>("api/v1/customers/groups", request, authenticated: true, ct)).Id;

    public Task DeleteGroupAsync(Guid id, CancellationToken ct = default) =>
        api.DeleteAsync($"api/v1/customers/groups/{id}", ct);
}

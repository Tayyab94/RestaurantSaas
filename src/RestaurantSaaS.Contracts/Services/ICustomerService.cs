using RestaurantSaaS.Contracts.Dtos;
using RestaurantSaaS.Contracts.Paging;

namespace RestaurantSaaS.Contracts.Services;

/// <summary>Customers and customer groups (M08).</summary>
public interface ICustomerService
{
    /// <summary>One page of customers. Search matches name, code, email and any part of a phone number. Status: all, active or blocked.</summary>
    Task<PagedResult<CustomerListItemDto>> GetPageAsync(PageRequest request, Guid? groupId, string? status, CancellationToken ct = default);

    Task<CustomerDto> GetAsync(Guid id, CancellationToken ct = default);

    /// <summary>Quick lookup by phone (3 digits or more) or by name (2 letters or more). Returns at most <paramref name="max"/> customers.</summary>
    Task<IReadOnlyList<CustomerLookupDto>> LookupAsync(string term, int max = 10, CancellationToken ct = default);

    Task<Guid> SaveAsync(SaveCustomerRequest request, CancellationToken ct = default);

    Task SetBlockedAsync(Guid id, bool isBlocked, CancellationToken ct = default);

    /// <summary>Deletes a customer who has no orders, balance, advance or points. Others can be blocked instead.</summary>
    Task DeleteAsync(Guid id, CancellationToken ct = default);

    Task<IReadOnlyList<CustomerGroupDto>> GetGroupsAsync(CancellationToken ct = default);

    Task<Guid> SaveGroupAsync(SaveCustomerGroupRequest request, CancellationToken ct = default);

    /// <summary>Deletes a group that has no customers.</summary>
    Task DeleteGroupAsync(Guid id, CancellationToken ct = default);
}

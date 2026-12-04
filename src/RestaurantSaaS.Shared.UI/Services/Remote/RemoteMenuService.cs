using RestaurantSaaS.Contracts.Dtos;
using RestaurantSaaS.Contracts.Paging;
using RestaurantSaaS.Contracts.Services;

namespace RestaurantSaaS.Shared.UI.Services.Remote;

internal sealed class RemoteMenuService(RemoteApiClient api) : IMenuService
{
    private sealed record Created(Guid Id);

    public async Task<IReadOnlyList<MenuCategoryDto>> GetCategoriesAsync(CancellationToken ct = default) =>
        await api.GetAsync<List<MenuCategoryDto>>("api/v1/menu/categories", ct);

    public async Task<Guid> SaveCategoryAsync(SaveMenuCategoryRequest request, CancellationToken ct = default) =>
        (await api.PostAsync<Created>("api/v1/menu/categories", request, authenticated: true, ct)).Id;

    public Task DeleteCategoryAsync(Guid id, CancellationToken ct = default) =>
        api.DeleteAsync($"api/v1/menu/categories/{id}", ct);

    public async Task<IReadOnlyList<StationDto>> GetStationsAsync(CancellationToken ct = default) =>
        await api.GetAsync<List<StationDto>>("api/v1/menu/stations", ct);

    public async Task<Guid> SaveStationAsync(SaveStationRequest request, CancellationToken ct = default) =>
        (await api.PostAsync<Created>("api/v1/menu/stations", request, authenticated: true, ct)).Id;

    public Task DeleteStationAsync(Guid id, CancellationToken ct = default) =>
        api.DeleteAsync($"api/v1/menu/stations/{id}", ct);

    public Task<PagedResult<MenuItemListItemDto>> GetItemsPageAsync(PageRequest request, Guid? categoryId, string? status, CancellationToken ct = default)
    {
        var query = RemoteQuery.For(request);

        if (categoryId is { } id)
        {
            query += $"&categoryId={id}";
        }

        if (!string.IsNullOrWhiteSpace(status))
        {
            query += $"&status={Uri.EscapeDataString(status)}";
        }

        return api.GetAsync<PagedResult<MenuItemListItemDto>>($"api/v1/menu/items?{query}", ct);
    }

    public Task<MenuItemDto> GetItemAsync(Guid id, CancellationToken ct = default) =>
        api.GetAsync<MenuItemDto>($"api/v1/menu/items/{id}", ct);

    public async Task<Guid> SaveItemAsync(SaveMenuItemRequest request, CancellationToken ct = default) =>
        (await api.PostAsync<Created>("api/v1/menu/items", request, authenticated: true, ct)).Id;

    public Task SetItemActiveAsync(Guid id, bool isActive, CancellationToken ct = default) =>
        api.PutAsync($"api/v1/menu/items/{id}/active", new SetMenuItemActiveRequest(isActive), ct);

    public async Task<string?> GetItemImageAsync(Guid id, CancellationToken ct = default) =>
        (await api.GetAsync<MenuItemImageDto>($"api/v1/menu/items/{id}/image", ct)).DataUri;

    public Task SetItemImageAsync(Guid id, string? dataUri, CancellationToken ct = default) =>
        api.PutAsync($"api/v1/menu/items/{id}/image", new SetMenuItemImageRequest(dataUri), ct);

    public async Task<IReadOnlyList<PriceHistoryDto>> GetPriceHistoryAsync(Guid id, CancellationToken ct = default) =>
        await api.GetAsync<List<PriceHistoryDto>>($"api/v1/menu/items/{id}/price-history", ct);

    public async Task<IReadOnlyList<ModifierGroupDto>> GetModifierGroupsAsync(CancellationToken ct = default) =>
        await api.GetAsync<List<ModifierGroupDto>>("api/v1/menu/modifier-groups", ct);

    public async Task<Guid> SaveModifierGroupAsync(SaveModifierGroupRequest request, CancellationToken ct = default) =>
        (await api.PostAsync<Created>("api/v1/menu/modifier-groups", request, authenticated: true, ct)).Id;

    public Task DeleteModifierGroupAsync(Guid id, CancellationToken ct = default) =>
        api.DeleteAsync($"api/v1/menu/modifier-groups/{id}", ct);

    public Task<PosMenuDto> GetPosMenuAsync(CancellationToken ct = default) =>
        api.GetAsync<PosMenuDto>("api/v1/menu/pos", ct);

    public Task<SampleMenuResultDto> CreateSampleMenuAsync(CancellationToken ct = default) =>
        api.PostAsync<SampleMenuResultDto>("api/v1/menu/sample", null, authenticated: true, ct);
}

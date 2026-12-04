using RestaurantSaaS.Application.Features.Menu;
using RestaurantSaaS.Contracts.Dtos;
using RestaurantSaaS.Contracts.Paging;
using RestaurantSaaS.Contracts.Services;

namespace RestaurantSaaS.Application.Services;

internal sealed class LocalMenuService(LocalExecutor executor) : IMenuService
{
    public Task<IReadOnlyList<MenuCategoryDto>> GetCategoriesAsync(CancellationToken ct = default) =>
        executor.SendAsync(new GetMenuCategoriesQuery(), ct);

    public Task<Guid> SaveCategoryAsync(SaveMenuCategoryRequest request, CancellationToken ct = default) =>
        executor.SendAsync(
            new SaveMenuCategoryCommand(
                request.Id, request.ParentId, request.Name, request.NameUrdu, request.Code, request.ColorHex, request.SortOrder, request.IsActive),
            ct);

    public async Task DeleteCategoryAsync(Guid id, CancellationToken ct = default) =>
        await executor.SendAsync(new DeleteMenuCategoryCommand(id), ct);

    public Task<IReadOnlyList<StationDto>> GetStationsAsync(CancellationToken ct = default) =>
        executor.SendAsync(new GetStationsQuery(), ct);

    public Task<Guid> SaveStationAsync(SaveStationRequest request, CancellationToken ct = default) =>
        executor.SendAsync(new SaveStationCommand(request.Id, request.BranchId, request.Name, request.NameUrdu, request.SortOrder), ct);

    public async Task DeleteStationAsync(Guid id, CancellationToken ct = default) =>
        await executor.SendAsync(new DeleteStationCommand(id), ct);

    public Task<PagedResult<MenuItemListItemDto>> GetItemsPageAsync(PageRequest request, Guid? categoryId, string? status, CancellationToken ct = default) =>
        executor.SendAsync(new GetMenuItemsPageQuery(request, categoryId, status), ct);

    public Task<MenuItemDto> GetItemAsync(Guid id, CancellationToken ct = default) =>
        executor.SendAsync(new GetMenuItemQuery(id), ct);

    public Task<Guid> SaveItemAsync(SaveMenuItemRequest request, CancellationToken ct = default) =>
        executor.SendAsync(
            new SaveMenuItemCommand(
                request.Id, request.Code, request.Name, request.NameUrdu, request.KitchenName, request.KitchenNameUrdu,
                request.Description, request.CategoryId, request.StationId, request.ItemType, request.BasePrice, request.CostPrice,
                request.TaxRateId, request.PriceIncludesTax, request.PrepTimeMinutes, request.AllowDiscount, request.IsOpenPrice,
                request.IsActive, request.ShowOnPos, request.IsFavorite, request.SortOrder, request.ColorHex,
                request.Variants, request.ModifierGroupIds, request.PriceChangeReason),
            ct);

    public async Task SetItemActiveAsync(Guid id, bool isActive, CancellationToken ct = default) =>
        await executor.SendAsync(new SetMenuItemActiveCommand(id, isActive), ct);

    public Task<string?> GetItemImageAsync(Guid id, CancellationToken ct = default) =>
        executor.SendAsync(new GetMenuItemImageQuery(id), ct);

    public async Task SetItemImageAsync(Guid id, string? dataUri, CancellationToken ct = default) =>
        await executor.SendAsync(new SetMenuItemImageCommand(id, dataUri), ct);

    public Task<IReadOnlyList<PriceHistoryDto>> GetPriceHistoryAsync(Guid id, CancellationToken ct = default) =>
        executor.SendAsync(new GetPriceHistoryQuery(id), ct);

    public Task<IReadOnlyList<ModifierGroupDto>> GetModifierGroupsAsync(CancellationToken ct = default) =>
        executor.SendAsync(new GetModifierGroupsQuery(), ct);

    public Task<Guid> SaveModifierGroupAsync(SaveModifierGroupRequest request, CancellationToken ct = default) =>
        executor.SendAsync(
            new SaveModifierGroupCommand(request.Id, request.Name, request.MinSelect, request.MaxSelect, request.IsRequired, request.Modifiers),
            ct);

    public async Task DeleteModifierGroupAsync(Guid id, CancellationToken ct = default) =>
        await executor.SendAsync(new DeleteModifierGroupCommand(id), ct);

    public Task<PosMenuDto> GetPosMenuAsync(CancellationToken ct = default) =>
        executor.SendAsync(new GetPosMenuQuery(), ct);

    public Task<SampleMenuResultDto> CreateSampleMenuAsync(CancellationToken ct = default) =>
        executor.SendAsync(new CreateSampleMenuCommand(), ct);
}

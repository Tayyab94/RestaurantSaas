using RestaurantSaaS.Contracts.Dtos;
using RestaurantSaaS.Contracts.Paging;

namespace RestaurantSaaS.Contracts.Services;

/// <summary>Menu management (M06): categories, items, variants, modifiers, kitchen stations, price history and the POS view.</summary>
public interface IMenuService
{
    Task<IReadOnlyList<MenuCategoryDto>> GetCategoriesAsync(CancellationToken ct = default);

    /// <summary>Creates a category (Id null) or changes one.</summary>
    Task<Guid> SaveCategoryAsync(SaveMenuCategoryRequest request, CancellationToken ct = default);

    /// <summary>Deletes a category that has no items and no sub-categories.</summary>
    Task DeleteCategoryAsync(Guid id, CancellationToken ct = default);

    Task<IReadOnlyList<StationDto>> GetStationsAsync(CancellationToken ct = default);

    Task<Guid> SaveStationAsync(SaveStationRequest request, CancellationToken ct = default);

    /// <summary>Deletes a station that no item uses.</summary>
    Task DeleteStationAsync(Guid id, CancellationToken ct = default);

    /// <summary>
    /// A page of items. Sort is name, code, price or category. Search looks at name, Urdu name, code and category.
    /// Status is "active", "off" or empty for all.
    /// </summary>
    Task<PagedResult<MenuItemListItemDto>> GetItemsPageAsync(PageRequest request, Guid? categoryId, string? status, CancellationToken ct = default);

    Task<MenuItemDto> GetItemAsync(Guid id, CancellationToken ct = default);

    /// <summary>Creates an item (Id null) or changes one, with its variants and modifier groups.</summary>
    Task<Guid> SaveItemAsync(SaveMenuItemRequest request, CancellationToken ct = default);

    /// <summary>Turns an item on or off. An item is never deleted; an off item disappears from the POS.</summary>
    Task SetItemActiveAsync(Guid id, bool isActive, CancellationToken ct = default);

    /// <summary>The picture (data URI of a PNG or JPEG up to about 100 KB) or null.</summary>
    Task<string?> GetItemImageAsync(Guid id, CancellationToken ct = default);

    /// <summary>Sets the picture of a saved item, or removes it when null.</summary>
    Task SetItemImageAsync(Guid id, string? dataUri, CancellationToken ct = default);

    Task<IReadOnlyList<PriceHistoryDto>> GetPriceHistoryAsync(Guid id, CancellationToken ct = default);

    Task<IReadOnlyList<ModifierGroupDto>> GetModifierGroupsAsync(CancellationToken ct = default);

    Task<Guid> SaveModifierGroupAsync(SaveModifierGroupRequest request, CancellationToken ct = default);

    /// <summary>Deletes a group that no item uses.</summary>
    Task DeleteModifierGroupAsync(Guid id, CancellationToken ct = default);

    Task<PosMenuDto> GetPosMenuAsync(CancellationToken ct = default);

    /// <summary>Adds a sample menu of 60 items. Only allowed while the business has no categories and no items.</summary>
    Task<SampleMenuResultDto> CreateSampleMenuAsync(CancellationToken ct = default);
}

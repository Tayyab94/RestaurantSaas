namespace RestaurantSaaS.Contracts.Dtos;

// ----- Categories (FR-M06-01) -----

/// <summary>A category or a sub-category (two levels at most). ItemCount counts the items placed directly in it.</summary>
public sealed record MenuCategoryDto(
    Guid Id,
    Guid? ParentId,
    string? ParentName,
    string Name,
    string? NameUrdu,
    string? Code,
    string? ColorHex,
    int SortOrder,
    bool IsActive,
    int ItemCount);

/// <summary>Id null creates a category. SortOrder 0 or less puts a new category at the end. ColorHex is #RRGGBB or empty.</summary>
public sealed record SaveMenuCategoryRequest(
    Guid? Id,
    Guid? ParentId,
    string Name,
    string? NameUrdu,
    string? Code,
    string? ColorHex,
    int SortOrder,
    bool IsActive);

// ----- Kitchen stations -----

/// <summary>A kitchen station of one branch (grill, fry, bar...). Printers and KDS are added in later modules.</summary>
public sealed record StationDto(Guid Id, Guid BranchId, string BranchName, string Name, string? NameUrdu, int SortOrder);

/// <summary>Id null creates a station. The branch of a saved station cannot be changed.</summary>
public sealed record SaveStationRequest(Guid? Id, Guid BranchId, string Name, string? NameUrdu, int SortOrder);

// ----- Items (FR-M06-01, FR-M06-02, FR-M06-04, FR-M06-05) -----

/// <summary>One row of the item list. ItemType is Food, Drink, Retail or Service.</summary>
public sealed record MenuItemListItemDto(
    Guid Id,
    string Code,
    string Name,
    string? NameUrdu,
    Guid CategoryId,
    string CategoryName,
    string ItemType,
    decimal BasePrice,
    int VariantCount,
    int ModifierGroupCount,
    string? ColorHex,
    bool IsActive,
    bool IsAvailable,
    bool ShowOnPos,
    bool IsFavorite);

/// <summary>
/// A size or portion of an item (Small, Medium, Large...). Id null creates it.
/// When an item has variants, its own price is the price of the default variant.
/// </summary>
public sealed record ItemVariantDto(Guid? Id, string Name, decimal Price, decimal CostPrice, bool IsDefault, int SortOrder);

/// <summary>One item with its variants and the ids of its modifier groups (in display order). The picture is read with GetItemImageAsync.</summary>
public sealed record MenuItemDto(
    Guid Id,
    string Code,
    string Name,
    string? NameUrdu,
    string? KitchenName,
    string? KitchenNameUrdu,
    string? Description,
    Guid CategoryId,
    Guid? StationId,
    string ItemType,
    decimal BasePrice,
    decimal CostPrice,
    Guid? TaxRateId,
    bool PriceIncludesTax,
    int? PrepTimeMinutes,
    bool AllowDiscount,
    bool IsOpenPrice,
    bool IsActive,
    bool IsAvailable,
    bool ShowOnPos,
    bool IsFavorite,
    int SortOrder,
    string? ColorHex,
    bool HasImage,
    IReadOnlyList<ItemVariantDto> Variants,
    IReadOnlyList<Guid> ModifierGroupIds);

/// <summary>
/// Id null creates an item. A blank Code is made by the system (ITM-000001...). The variants and the modifier groups are
/// replaced by the lists sent. PriceChangeReason is written to the price history when a price changes.
/// </summary>
public sealed record SaveMenuItemRequest(
    Guid? Id,
    string? Code,
    string Name,
    string? NameUrdu,
    string? KitchenName,
    string? KitchenNameUrdu,
    string? Description,
    Guid CategoryId,
    Guid? StationId,
    string ItemType,
    decimal BasePrice,
    decimal CostPrice,
    Guid? TaxRateId,
    bool PriceIncludesTax,
    int? PrepTimeMinutes,
    bool AllowDiscount,
    bool IsOpenPrice,
    bool IsActive,
    bool ShowOnPos,
    bool IsFavorite,
    int SortOrder,
    string? ColorHex,
    IReadOnlyList<ItemVariantDto> Variants,
    IReadOnlyList<Guid> ModifierGroupIds,
    string? PriceChangeReason);

public sealed record SetMenuItemActiveRequest(bool IsActive);

/// <summary>The picture of an item as a data URI (PNG or JPEG), or null when it has none.</summary>
public sealed record MenuItemImageDto(string? DataUri);

public sealed record SetMenuItemImageRequest(string? DataUri);

/// <summary>One price change. VariantName is empty when the price of the item itself changed.</summary>
public sealed record PriceHistoryDto(
    DateTime ChangedAt,
    string? ChangedBy,
    string? VariantName,
    decimal OldPrice,
    decimal NewPrice,
    string? Reason);

// ----- Modifier groups (FR-M06-03) -----

/// <summary>One choice inside a group (extra cheese, no onion...). Id null creates it. Price is added to the item price.</summary>
public sealed record ModifierDto(Guid? Id, string Name, string? NameUrdu, decimal Price, bool IsDefault, int SortOrder);

/// <summary>A group of choices. A required group asks for at least MinSelect (1 or more) choices; MaxSelect is the most allowed.</summary>
public sealed record ModifierGroupDto(
    Guid Id,
    string Name,
    int MinSelect,
    int MaxSelect,
    bool IsRequired,
    int ItemCount,
    IReadOnlyList<ModifierDto> Modifiers);

/// <summary>Id null creates a group. The modifiers are replaced by the list sent.</summary>
public sealed record SaveModifierGroupRequest(
    Guid? Id,
    string Name,
    int MinSelect,
    int MaxSelect,
    bool IsRequired,
    IReadOnlyList<ModifierDto> Modifiers);

// ----- POS view (done-when check of M06, reused by M09) -----

public sealed record PosCategoryDto(Guid Id, Guid? ParentId, string Name, string? NameUrdu, string? ColorHex);

public sealed record PosItemDto(
    Guid Id,
    Guid CategoryId,
    string Code,
    string Name,
    string? NameUrdu,
    decimal Price,
    bool HasVariants,
    bool HasModifiers,
    bool IsOpenPrice,
    bool IsFavorite,
    string? ColorHex);

/// <summary>What the POS shows: only active categories and the items that are on, available and allowed on the POS.</summary>
public sealed record PosMenuDto(IReadOnlyList<PosCategoryDto> Categories, IReadOnlyList<PosItemDto> Items);

public sealed record SampleMenuResultDto(int Categories, int Items, int ModifierGroups);

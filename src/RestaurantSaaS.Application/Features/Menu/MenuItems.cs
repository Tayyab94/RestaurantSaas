using FluentValidation;
using Microsoft.EntityFrameworkCore;
using RestaurantSaaS.Application.Abstractions;
using RestaurantSaaS.Application.Common.Exceptions;
using RestaurantSaaS.Application.Common.Paging;
using RestaurantSaaS.Application.Features.Audit;
using RestaurantSaaS.Application.Features.Onboarding;
using RestaurantSaaS.Application.Features.Settings;
using RestaurantSaaS.Application.Messaging;
using RestaurantSaaS.Application.Security;
using RestaurantSaaS.Contracts.Dtos;
using RestaurantSaaS.Contracts.Paging;
using RestaurantSaaS.Domain.Entities;
using RestaurantSaaS.Domain.Enums;
using RestaurantSaaS.Domain.Security;

namespace RestaurantSaaS.Application.Features.Menu;

// FR-M06-01, FR-M06-02, FR-M06-04, FR-M06-05: items with price, tax, station, variants, modifier groups, colour and on/off.
// An item is never deleted (orders will point to it): it is turned off. Variants and links can be removed.

/// <summary>Codes made by the system look like ITM-000001. A code typed by the user can be anything unique.</summary>
internal static class ItemCodes
{
    public const string Prefix = "ITM-";

    public static string Format(int number) => $"{Prefix}{number:D6}";

    public static async Task<int> NextNumberAsync(IApplicationDbContext db, CancellationToken ct)
    {
        var codes = await db.Set<MenuItem>().AsNoTracking()
            .Where(i => i.Code.StartsWith(Prefix))
            .Select(i => i.Code)
            .ToListAsync(ct);

        var max = 0;

        foreach (var code in codes)
        {
            if (int.TryParse(code.AsSpan(Prefix.Length), out var number) && number > max)
            {
                max = number;
            }
        }

        return max + 1;
    }
}

// ----- List -----

[RequirePermission(Permissions.MenuView)]
public sealed record GetMenuItemsPageQuery(PageRequest Page, Guid? CategoryId, string? Status) : IRequest<PagedResult<MenuItemListItemDto>>;

internal sealed class GetMenuItemsPageHandler(IApplicationDbContext db)
    : IRequestHandler<GetMenuItemsPageQuery, PagedResult<MenuItemListItemDto>>
{
    public async Task<PagedResult<MenuItemListItemDto>> HandleAsync(GetMenuItemsPageQuery request, CancellationToken ct)
    {
        var page = request.Page;
        IQueryable<MenuItem> query = db.Set<MenuItem>().AsNoTracking();

        if (!string.IsNullOrWhiteSpace(page.Search))
        {
            var term = page.Search.Trim();

            query = query.Where(i =>
                i.Name.Contains(term)
                || i.Code.Contains(term)
                || (i.NameUrdu != null && i.NameUrdu.Contains(term))
                || i.Category.Name.Contains(term));
        }

        if (request.CategoryId is { } categoryId)
        {
            // A top-level category also shows the items of its sub-categories.
            query = query.Where(i => i.CategoryId == categoryId || i.Category.ParentId == categoryId);
        }

        query = (request.Status?.Trim().ToLowerInvariant()) switch
        {
            null or "" or "all" => query,
            "active" => query.Where(i => i.IsActive),
            "off" => query.Where(i => !i.IsActive),
            _ => throw new RequestRejectedException("invalid_status", $"The status '{request.Status}' is not allowed."),
        };

        query = (page.Sort?.ToLowerInvariant(), page.Desc) switch
        {
            (null, _) => query.OrderBy(i => i.Name).ThenBy(i => i.Id),
            ("name", false) => query.OrderBy(i => i.Name).ThenBy(i => i.Id),
            ("name", true) => query.OrderByDescending(i => i.Name).ThenByDescending(i => i.Id),
            ("code", false) => query.OrderBy(i => i.Code).ThenBy(i => i.Id),
            ("code", true) => query.OrderByDescending(i => i.Code).ThenByDescending(i => i.Id),
            ("price", false) => query.OrderBy(i => i.BasePrice).ThenBy(i => i.Id),
            ("price", true) => query.OrderByDescending(i => i.BasePrice).ThenByDescending(i => i.Id),
            ("category", false) => query.OrderBy(i => i.Category.Name).ThenBy(i => i.Name).ThenBy(i => i.Id),
            ("category", true) => query.OrderByDescending(i => i.Category.Name).ThenByDescending(i => i.Name).ThenByDescending(i => i.Id),
            _ => throw new RequestRejectedException("invalid_sort", $"Sorting by '{page.Sort}' is not allowed."),
        };

        return await query
            .Select(i => new MenuItemListItemDto(
                i.Id,
                i.Code,
                i.Name,
                i.NameUrdu,
                i.CategoryId,
                i.Category.Name,
                i.ItemType.ToString(),
                i.BasePrice,
                db.Set<ItemVariant>().Count(v => v.MenuItemId == i.Id),
                db.Set<ItemModifierGroup>().Count(l => l.MenuItemId == i.Id),
                i.ColorHex ?? i.Category.ColorHex,
                i.IsActive,
                i.IsAvailable,
                i.ShowOnPos,
                i.IsFavorite))
            .ToPagedResultAsync(page, ct);
    }
}

// ----- One item -----

[RequirePermission(Permissions.MenuView)]
public sealed record GetMenuItemQuery(Guid Id) : IRequest<MenuItemDto>;

internal sealed class GetMenuItemHandler(IApplicationDbContext db) : IRequestHandler<GetMenuItemQuery, MenuItemDto>
{
    public async Task<MenuItemDto> HandleAsync(GetMenuItemQuery request, CancellationToken ct)
    {
        // The picture is not loaded here (it can be large); only "has a picture" is read.
        var item = await db.Set<MenuItem>().AsNoTracking()
            .Where(i => i.Id == request.Id)
            .Select(i => new
            {
                i.Id,
                i.Code,
                i.Name,
                i.NameUrdu,
                i.KitchenName,
                i.KitchenNameUrdu,
                i.Description,
                i.CategoryId,
                i.StationId,
                i.ItemType,
                i.BasePrice,
                i.CostPrice,
                i.TaxRateId,
                i.PriceIncludesTax,
                i.PrepTimeMinutes,
                i.AllowDiscount,
                i.IsOpenPrice,
                i.IsActive,
                i.IsAvailable,
                i.ShowOnPos,
                i.IsFavorite,
                i.SortOrder,
                i.ColorHex,
                HasImage = i.ImageUrl != null,
            })
            .FirstOrDefaultAsync(ct)
            ?? throw new RequestRejectedException("menu_item_not_found", "The item does not exist.");

        var variants = await db.Set<ItemVariant>().AsNoTracking()
            .Where(v => v.MenuItemId == item.Id)
            .OrderBy(v => v.SortOrder).ThenBy(v => v.Name).ThenBy(v => v.Id)
            .Select(v => new ItemVariantDto(v.Id, v.Name, v.Price, v.CostPrice, v.IsDefault, v.SortOrder))
            .ToListAsync(ct);

        var groupIds = await db.Set<ItemModifierGroup>().AsNoTracking()
            .Where(l => l.MenuItemId == item.Id)
            .OrderBy(l => l.SortOrder).ThenBy(l => l.Id)
            .Select(l => l.ModifierGroupId)
            .ToListAsync(ct);

        return new MenuItemDto(
            item.Id,
            item.Code,
            item.Name,
            item.NameUrdu,
            item.KitchenName,
            item.KitchenNameUrdu,
            item.Description,
            item.CategoryId,
            item.StationId,
            item.ItemType.ToString(),
            item.BasePrice,
            item.CostPrice,
            item.TaxRateId,
            item.PriceIncludesTax,
            item.PrepTimeMinutes,
            item.AllowDiscount,
            item.IsOpenPrice,
            item.IsActive,
            item.IsAvailable,
            item.ShowOnPos,
            item.IsFavorite,
            item.SortOrder,
            item.ColorHex,
            item.HasImage,
            variants,
            groupIds);
    }
}

// ----- Save -----

[RequirePermission(Permissions.MenuManage)]
public sealed record SaveMenuItemCommand(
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
    string? PriceChangeReason) : IRequest<Guid>;

internal sealed class SaveMenuItemValidator : AbstractValidator<SaveMenuItemCommand>
{
    public SaveMenuItemValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Code).MaximumLength(100);
        RuleFor(x => x.NameUrdu).MaximumLength(200);
        RuleFor(x => x.KitchenName).MaximumLength(200);
        RuleFor(x => x.KitchenNameUrdu).MaximumLength(200);
        RuleFor(x => x.Description).MaximumLength(1000);
        RuleFor(x => x.PriceChangeReason).MaximumLength(1000);
        RuleFor(x => x.CategoryId).NotEmpty().WithMessage("Choose a category.");
        RuleFor(x => x.ItemType).Must(v => Enum.GetNames<MenuItemItemType>().Contains(v)).WithMessage("Choose Food, Drink, Retail or Service.");
        RuleFor(x => x.BasePrice).InclusiveBetween(0m, MenuRules.MaxPrice);
        RuleFor(x => x.CostPrice).InclusiveBetween(0m, MenuRules.MaxPrice);
        RuleFor(x => x.PrepTimeMinutes).InclusiveBetween(1, 600).When(x => x.PrepTimeMinutes.HasValue);
        RuleFor(x => x.SortOrder).InclusiveBetween(0, 100_000);
        RuleFor(x => x.ColorHex).Must(MenuRules.IsHexColor).WithMessage("Use a colour like #D35400.");

        RuleFor(x => x.Variants).NotNull();
        RuleFor(x => x.ModifierGroupIds).NotNull();

        When(x => x.Variants is not null, () =>
        {
            RuleFor(x => x.Variants).Must(v => v.Count <= 20).WithMessage("An item can have at most 20 variants.");

            RuleForEach(x => x.Variants).ChildRules(variant =>
            {
                variant.RuleFor(v => v.Name).NotEmpty().MaximumLength(200);
                variant.RuleFor(v => v.Price).InclusiveBetween(0m, MenuRules.MaxPrice);
                variant.RuleFor(v => v.CostPrice).InclusiveBetween(0m, MenuRules.MaxPrice);
            });

            RuleFor(x => x.Variants)
                .Must(v => v.Count(variant => variant.IsDefault) <= 1)
                .WithMessage("Only one variant can be the default.");

            RuleFor(x => x.Variants)
                .Must(v => v.Select(variant => (variant.Name ?? string.Empty).Trim().ToUpperInvariant()).Distinct().Count() == v.Count)
                .WithMessage("Two variants have the same name.");

            RuleFor(x => x.IsOpenPrice)
                .Must((command, isOpenPrice) => !(isOpenPrice && command.Variants.Count > 0))
                .WithMessage("An open-price item cannot have variants.");
        });

        When(x => x.ModifierGroupIds is not null, () =>
        {
            RuleFor(x => x.ModifierGroupIds)
                .Must(ids => ids.Count <= 30 && ids.Distinct().Count() == ids.Count)
                .WithMessage("Choose each modifier group once (at most 30).");
        });
    }
}

internal sealed class SaveMenuItemHandler(IApplicationDbContext db, ICurrentUser current, AuditTrail audit, IClock clock)
    : IRequestHandler<SaveMenuItemCommand, Guid>
{
    public async Task<Guid> HandleAsync(SaveMenuItemCommand request, CancellationToken ct)
    {
        var tenantId = current.TenantId
            ?? throw new RequestRejectedException("no_tenant", "A menu belongs to a business.");

        var userId = current.UserId
            ?? throw new RequestRejectedException("no_user", "Sign in again to save the item.");

        var name = request.Name.Trim();
        var isNew = request.Id is null;
        var requested = request.Variants.ToList();
        var groupIds = request.ModifierGroupIds.ToList();

        if (!await db.Set<MenuCategory>().AnyAsync(c => c.Id == request.CategoryId, ct))
        {
            throw new RequestRejectedException("category_not_found", "The category does not exist.");
        }

        if (request.StationId is { } stationId && !await db.Set<Station>().AnyAsync(s => s.Id == stationId, ct))
        {
            throw new RequestRejectedException("station_not_found", "The kitchen station does not exist.");
        }

        if (request.TaxRateId is { } taxRateId && !await db.Set<TaxRate>().AnyAsync(t => t.Id == taxRateId, ct))
        {
            throw new RequestRejectedException("tax_rate_not_found", "The tax does not exist.");
        }

        if (groupIds.Count > 0 && await db.Set<ModifierGroup>().CountAsync(g => groupIds.Contains(g.Id), ct) != groupIds.Count)
        {
            throw new RequestRejectedException("modifier_group_not_found", "A modifier group does not exist.");
        }

        if (await db.Set<MenuItem>().AnyAsync(i => i.CategoryId == request.CategoryId && i.Name == name && i.Id != request.Id, ct))
        {
            throw new RequestRejectedException("menu_item_exists", "An item with this name already exists in this category.");
        }

        var code = MenuRules.Clean(request.Code);

        if (code is not null && await db.Set<MenuItem>().AnyAsync(i => i.Code == code && i.Id != request.Id, ct))
        {
            throw new RequestRejectedException("menu_item_code_exists", "Another item already uses this code.");
        }

        MenuItem item;
        var oldVariants = new List<ItemVariant>();
        var oldLinks = new List<ItemModifierGroup>();
        object? before = null;
        var oldPrice = 0m;

        if (isNew)
        {
            var codeValue = code ?? ItemCodes.Format(await ItemCodes.NextNumberAsync(db, ct));
            var last = await db.Set<MenuItem>().Where(i => i.CategoryId == request.CategoryId).Select(i => (int?)i.SortOrder).MaxAsync(ct) ?? 0;

            item = new MenuItem
            {
                TenantId = tenantId,
                Code = codeValue,
                IsAvailable = true,
                SortOrder = request.SortOrder > 0 ? request.SortOrder : last + 1,
            };

            db.Set<MenuItem>().Add(item);
        }
        else
        {
            item = await db.Set<MenuItem>().FirstOrDefaultAsync(i => i.Id == request.Id, ct)
                ?? throw new RequestRejectedException("menu_item_not_found", "The item does not exist.");

            oldVariants = await db.Set<ItemVariant>().Where(v => v.MenuItemId == item.Id).ToListAsync(ct);
            oldLinks = await db.Set<ItemModifierGroup>().Where(l => l.MenuItemId == item.Id).ToListAsync(ct);
            oldPrice = item.BasePrice;
            before = new { item.Name, item.CategoryId, item.BasePrice, item.IsActive, item.ShowOnPos };

            if (code is not null)
            {
                item.Code = code;
            }

            if (request.SortOrder > 0)
            {
                item.SortOrder = request.SortOrder;
            }
        }

        var reason = MenuRules.Clean(request.PriceChangeReason);

        void AddHistory(Guid? variantId, decimal oldValue, decimal newValue) =>
            db.Set<MenuItemPriceHistory>().Add(new MenuItemPriceHistory
            {
                TenantId = tenantId,
                MenuItemId = item.Id,
                VariantId = variantId,
                OldPrice = oldValue,
                NewPrice = newValue,
                ChangedBy = userId,
                ChangedAt = clock.UtcNow,
                Reason = reason,
            });

        // Variants: the one marked default (or the first) sets the price of the item.
        var defaultIndex = requested.Count == 0 ? -1 : Math.Max(0, requested.FindIndex(v => v.IsDefault));
        var keep = new HashSet<Guid>();

        for (var index = 0; index < requested.Count; index++)
        {
            var row = requested[index];
            ItemVariant variant;

            if (row.Id is { } variantId)
            {
                variant = oldVariants.FirstOrDefault(v => v.Id == variantId)
                    ?? throw new RequestRejectedException("variant_not_found", "A variant of this item does not exist.");

                if (variant.Price != row.Price)
                {
                    AddHistory(variant.Id, variant.Price, row.Price);
                }
            }
            else
            {
                variant = new ItemVariant { TenantId = tenantId, MenuItemId = item.Id };
                db.Set<ItemVariant>().Add(variant);
            }

            keep.Add(variant.Id);
            variant.Name = row.Name.Trim();
            variant.Price = row.Price;
            variant.CostPrice = row.CostPrice;
            variant.IsDefault = index == defaultIndex;
            variant.SortOrder = index + 1;
        }

        foreach (var removed in oldVariants.Where(v => !keep.Contains(v.Id)))
        {
            db.Set<ItemVariant>().Remove(removed);
        }

        var defaultVariant = defaultIndex >= 0 ? requested[defaultIndex] : null;
        var newPrice = defaultVariant?.Price ?? request.BasePrice;

        // The history of the item's own price is kept only while the item has no variants (variants have their own history).
        if (!isNew && oldVariants.Count == 0 && requested.Count == 0 && oldPrice != newPrice)
        {
            AddHistory(null, oldPrice, newPrice);
        }

        item.CategoryId = request.CategoryId;
        item.StationId = request.StationId;
        item.Name = name;
        item.NameUrdu = MenuRules.Clean(request.NameUrdu);
        item.KitchenName = MenuRules.Clean(request.KitchenName);
        item.KitchenNameUrdu = MenuRules.Clean(request.KitchenNameUrdu);
        item.Description = MenuRules.Clean(request.Description);
        item.ItemType = Enum.Parse<MenuItemItemType>(request.ItemType);
        item.BasePrice = newPrice;
        item.CostPrice = defaultVariant?.CostPrice ?? request.CostPrice;
        item.TaxRateId = request.TaxRateId;
        item.PriceIncludesTax = request.TaxRateId.HasValue && request.PriceIncludesTax;
        item.PrepTimeMinutes = request.PrepTimeMinutes;
        item.AllowDiscount = request.AllowDiscount;
        item.IsOpenPrice = request.IsOpenPrice;
        item.IsActive = request.IsActive;
        item.ShowOnPos = request.ShowOnPos;
        item.IsFavorite = request.IsFavorite;
        item.ColorHex = MenuRules.Clean(request.ColorHex);

        // Modifier groups, in the order sent.
        foreach (var removedLink in oldLinks.Where(l => !groupIds.Contains(l.ModifierGroupId)))
        {
            db.Set<ItemModifierGroup>().Remove(removedLink);
        }

        for (var index = 0; index < groupIds.Count; index++)
        {
            var groupId = groupIds[index];
            var link = oldLinks.FirstOrDefault(l => l.ModifierGroupId == groupId);

            if (link is null)
            {
                db.Set<ItemModifierGroup>().Add(new ItemModifierGroup
                {
                    TenantId = tenantId,
                    MenuItemId = item.Id,
                    ModifierGroupId = groupId,
                    SortOrder = index + 1,
                });
            }
            else
            {
                link.SortOrder = index + 1;
            }
        }

        // FR-M06 / onboarding: the "menu" step ticks itself when the first item is saved.
        await OnboardingTick.DoneAsync(db, tenantId, userId, clock.UtcNow, OnboardingSteps.MenuKey, ct);

        audit.Add(
            isNew ? "menu.item.created" : "menu.item.updated",
            "MenuItem",
            item.Id,
            oldValues: before,
            newValues: new { item.Code, item.Name, item.CategoryId, item.BasePrice, item.IsActive, item.ShowOnPos, Variants = requested.Count });

        await db.SaveChangesAsync(ct);
        return item.Id;
    }
}

// ----- On / off (FR-M06-05) -----

[RequirePermission(Permissions.MenuManage)]
public sealed record SetMenuItemActiveCommand(Guid Id, bool IsActive) : IRequest<bool>;

internal sealed class SetMenuItemActiveHandler(IApplicationDbContext db, AuditTrail audit)
    : IRequestHandler<SetMenuItemActiveCommand, bool>
{
    public async Task<bool> HandleAsync(SetMenuItemActiveCommand request, CancellationToken ct)
    {
        var item = await db.Set<MenuItem>().FirstOrDefaultAsync(i => i.Id == request.Id, ct)
            ?? throw new RequestRejectedException("menu_item_not_found", "The item does not exist.");

        if (item.IsActive != request.IsActive)
        {
            item.IsActive = request.IsActive;

            audit.Add(
                request.IsActive ? "menu.item.turned_on" : "menu.item.turned_off",
                "MenuItem",
                item.Id,
                newValues: new { item.Code, item.Name, item.IsActive });

            await db.SaveChangesAsync(ct);
        }

        return true;
    }
}

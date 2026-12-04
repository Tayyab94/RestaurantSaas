using Microsoft.EntityFrameworkCore;
using RestaurantSaaS.Application.Abstractions;
using RestaurantSaaS.Application.Messaging;
using RestaurantSaaS.Application.Security;
using RestaurantSaaS.Contracts.Dtos;
using RestaurantSaaS.Domain.Entities;
using RestaurantSaaS.Domain.Security;

namespace RestaurantSaaS.Application.Features.Menu;

// The menu as the POS sees it (done-when check of M06). M09 (POS) must read the menu through this query.
//
// Rules (assumption confirmed with the owner):
//  - a category is shown when it is on and, for a sub-category, its parent is on too;
//  - an item is shown when it is on (IsActive), available (IsAvailable: the kitchen can switch it off, M14),
//    allowed on the POS (ShowOnPos) and its category is shown.

[RequirePermission(Permissions.MenuView)]
public sealed record GetPosMenuQuery : IRequest<PosMenuDto>;

internal sealed class GetPosMenuHandler(IApplicationDbContext db) : IRequestHandler<GetPosMenuQuery, PosMenuDto>
{
    public async Task<PosMenuDto> HandleAsync(GetPosMenuQuery request, CancellationToken ct)
    {
        var active = await db.Set<MenuCategory>().AsNoTracking()
            .Where(c => c.IsActive)
            .OrderBy(c => c.SortOrder).ThenBy(c => c.Name).ThenBy(c => c.Id)
            .ToListAsync(ct);

        var activeIds = active.Select(c => c.Id).ToHashSet();
        var shown = active.Where(c => c.ParentId is null || activeIds.Contains(c.ParentId.Value)).ToList();
        var shownIds = shown.Select(c => c.Id).ToList();

        var colorByCategory = shown.ToDictionary(c => c.Id, c => c.ColorHex);

        var items = await db.Set<MenuItem>().AsNoTracking()
            .Where(i => i.IsActive && i.IsAvailable && i.ShowOnPos && shownIds.Contains(i.CategoryId))
            .OrderBy(i => i.SortOrder).ThenBy(i => i.Name).ThenBy(i => i.Id)
            .Select(i => new
            {
                i.Id,
                i.CategoryId,
                i.Code,
                i.Name,
                i.NameUrdu,
                i.BasePrice,
                i.IsOpenPrice,
                i.IsFavorite,
                i.ColorHex,
                HasVariants = db.Set<ItemVariant>().Any(v => v.MenuItemId == i.Id),
                HasModifiers = db.Set<ItemModifierGroup>().Any(l => l.MenuItemId == i.Id),
            })
            .ToListAsync(ct);

        return new PosMenuDto(
            shown.Select(c => new PosCategoryDto(c.Id, c.ParentId, c.Name, c.NameUrdu, c.ColorHex)).ToList(),
            items
                .Select(i => new PosItemDto(
                    i.Id,
                    i.CategoryId,
                    i.Code,
                    i.Name,
                    i.NameUrdu,
                    i.BasePrice,
                    i.HasVariants,
                    i.HasModifiers,
                    i.IsOpenPrice,
                    i.IsFavorite,
                    i.ColorHex ?? colorByCategory.GetValueOrDefault(i.CategoryId)))
                .ToList());
    }
}

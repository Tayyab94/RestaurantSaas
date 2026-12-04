using Microsoft.EntityFrameworkCore;
using RestaurantSaaS.Application.Abstractions;
using RestaurantSaaS.Application.Common.Exceptions;
using RestaurantSaaS.Application.Messaging;
using RestaurantSaaS.Application.Security;
using RestaurantSaaS.Contracts.Dtos;
using RestaurantSaaS.Domain.Entities;
using RestaurantSaaS.Domain.Security;

namespace RestaurantSaaS.Application.Features.Menu;

// FR-M06: every change of an item price or a variant price is written by SaveMenuItemHandler. This reads the last 100.

[RequirePermission(Permissions.MenuView)]
public sealed record GetPriceHistoryQuery(Guid MenuItemId) : IRequest<IReadOnlyList<PriceHistoryDto>>;

internal sealed class GetPriceHistoryHandler(IApplicationDbContext db, ICurrentUser current)
    : IRequestHandler<GetPriceHistoryQuery, IReadOnlyList<PriceHistoryDto>>
{
    public async Task<IReadOnlyList<PriceHistoryDto>> HandleAsync(GetPriceHistoryQuery request, CancellationToken ct)
    {
        if (!await db.Set<MenuItem>().AnyAsync(i => i.Id == request.MenuItemId, ct))
        {
            throw new RequestRejectedException("menu_item_not_found", "The item does not exist.");
        }

        var rows = await db.Set<MenuItemPriceHistory>().AsNoTracking()
            .Where(h => h.MenuItemId == request.MenuItemId)
            .OrderByDescending(h => h.ChangedAt).ThenByDescending(h => h.Id)
            .Take(100)
            .Select(h => new
            {
                h.ChangedAt,
                h.ChangedBy,
                h.VariantId,
                h.OldPrice,
                h.NewPrice,
                h.Reason,
            })
            .ToListAsync(ct);

        var userIds = rows.Select(r => r.ChangedBy).Distinct().ToList();
        var users = await db.Users.AsNoTracking()
            .Where(u => userIds.Contains(u.Id))
            .Select(u => new { u.Id, u.UserName })
            .ToListAsync(ct);

        var userNames = users.ToDictionary(u => u.Id, u => u.UserName);

        // Variants may have been removed since; their names are still readable because deletes are soft.
        // The soft-delete filter is lifted here, so the business is checked explicitly.
        var tenantId = current.TenantId;
        var variantIds = rows.Where(r => r.VariantId.HasValue).Select(r => r.VariantId!.Value).Distinct().ToList();
        var variants = await db.Set<ItemVariant>().AsNoTracking()
            .IgnoreQueryFilters()
            .Where(v => v.TenantId == tenantId && v.MenuItemId == request.MenuItemId && variantIds.Contains(v.Id))
            .Select(v => new { v.Id, v.Name })
            .ToListAsync(ct);

        var variantNames = variants.ToDictionary(v => v.Id, v => v.Name);

        return rows
            .Select(r => new PriceHistoryDto(
                r.ChangedAt,
                userNames.GetValueOrDefault(r.ChangedBy),
                r.VariantId is { } variantId ? variantNames.GetValueOrDefault(variantId, "Removed variant") : null,
                r.OldPrice,
                r.NewPrice,
                r.Reason))
            .ToList();
    }
}

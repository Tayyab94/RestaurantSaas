using Microsoft.EntityFrameworkCore;
using RestaurantSaaS.Application.Abstractions;
using RestaurantSaaS.Application.Common.Exceptions;
using RestaurantSaaS.Application.Features.Auth;
using RestaurantSaaS.Application.Messaging;
using RestaurantSaaS.Application.Security;
using RestaurantSaaS.Contracts.Dtos;
using RestaurantSaaS.Domain.Entities;
using RestaurantSaaS.Domain.Enums;
using RestaurantSaaS.Domain.Security;

namespace RestaurantSaaS.Application.Features.Orders;

// ----- One order -----

[RequirePermission(Permissions.OrderView)]
public sealed record GetOrderQuery(Guid Id) : IRequest<OrderDto>;

internal sealed class GetOrderHandler(IApplicationDbContext db) : IRequestHandler<GetOrderQuery, OrderDto>
{
    public Task<OrderDto> HandleAsync(GetOrderQuery request, CancellationToken ct) =>
        OrderReader.ReadAsync(db, request.Id, ct);
}

// ----- Open orders of a branch (a live list: no paging, newest first, at most 200) -----

[RequirePermission(Permissions.OrderView)]
public sealed record GetOpenOrdersQuery(Guid BranchId, string? Status, string? Search) : IRequest<IReadOnlyList<OrderListItemDto>>;

internal sealed class GetOpenOrdersHandler(IApplicationDbContext db)
    : IRequestHandler<GetOpenOrdersQuery, IReadOnlyList<OrderListItemDto>>
{
    private const int MaxRows = 200;

    public async Task<IReadOnlyList<OrderListItemDto>> HandleAsync(GetOpenOrdersQuery request, CancellationToken ct)
    {
        var query = db.Set<Order>().AsNoTracking()
            .Where(o => o.BranchId == request.BranchId && OrderRules.OpenStatuses.Contains(o.Status));

        query = (request.Status?.Trim().ToLowerInvariant()) switch
        {
            null or "" or "all" => query,
            "held" => query.Where(o => o.Status == OrderStatus.Held),
            "open" => query.Where(o => o.Status != OrderStatus.Held),
            _ => throw new RequestRejectedException("invalid_status", $"The status '{request.Status}' is not allowed."),
        };

        var term = request.Search?.Trim();

        if (!string.IsNullOrEmpty(term))
        {
            var number = int.TryParse(term, out var token) ? token : (int?)null;

            query = query.Where(o =>
                o.OrderNumber.Contains(term)
                || (o.CustomerName != null && o.CustomerName.Contains(term))
                || (o.CustomerPhone != null && o.CustomerPhone.Contains(term))
                || (number != null && o.TokenNumber == number)
                || db.Set<OrderTable>().Any(t => t.OrderId == o.Id && t.Table.TableNumber.Contains(term)));
        }

        var rows = await query
            .OrderByDescending(o => o.OpenedAt).ThenByDescending(o => o.Id)
            .Take(MaxRows)
            .Select(o => new
            {
                o.Id,
                o.OrderNumber,
                o.OrderType,
                o.Status,
                o.TokenNumber,
                o.CustomerName,
                WaiterName = o.Waiter.FullName,
                o.TotalAmount,
                o.OpenedAt,
            })
            .ToListAsync(ct);

        var ids = rows.Select(r => r.Id).ToList();

        var tables = ids.Count == 0
            ? []
            : await db.Set<OrderTable>().AsNoTracking()
                .Where(t => ids.Contains(t.OrderId))
                .Select(t => new { t.OrderId, t.Table.TableNumber })
                .ToListAsync(ct);

        var counts = ids.Count == 0
            ? []
            : await db.Set<OrderItem>().AsNoTracking()
                .Where(i => ids.Contains(i.OrderId) && !i.IsVoided)
                .GroupBy(i => i.OrderId)
                .Select(g => new { OrderId = g.Key, Count = g.Count() })
                .ToListAsync(ct);

        return rows
            .Select(r =>
            {
                var tableText = string.Join(", ", tables.Where(t => t.OrderId == r.Id).Select(t => t.TableNumber).OrderBy(n => n, StringComparer.OrdinalIgnoreCase));

                return new OrderListItemDto(
                    r.Id,
                    r.OrderNumber,
                    r.OrderType.ToString(),
                    r.Status.ToString(),
                    tableText.Length == 0 ? null : tableText,
                    r.TokenNumber,
                    r.CustomerName,
                    r.WaiterName,
                    counts.FirstOrDefault(c => c.OrderId == r.Id)?.Count ?? 0,
                    r.TotalAmount,
                    r.OpenedAt);
            })
            .ToList();
    }
}

// ----- Sizes and add-ons of one item (the item sheet) -----

[RequirePermission(Permissions.OrderCreate)]
public sealed record GetPosItemDetailQuery(Guid MenuItemId) : IRequest<PosItemDetailDto>;

internal sealed class GetPosItemDetailHandler(IApplicationDbContext db) : IRequestHandler<GetPosItemDetailQuery, PosItemDetailDto>
{
    public async Task<PosItemDetailDto> HandleAsync(GetPosItemDetailQuery request, CancellationToken ct)
    {
        var item = await db.Set<MenuItem>().AsNoTracking()
            .Where(i => i.Id == request.MenuItemId && i.IsActive)
            .Select(i => new { i.Id, i.Name, i.NameUrdu, i.BasePrice, i.IsOpenPrice })
            .FirstOrDefaultAsync(ct)
            ?? throw new RequestRejectedException("item_not_found", "The item does not exist.");

        var variants = await db.Set<ItemVariant>().AsNoTracking()
            .Where(v => v.MenuItemId == item.Id)
            .OrderBy(v => v.SortOrder).ThenBy(v => v.Price).ThenBy(v => v.Id)
            .Select(v => new PosVariantDto(v.Id, v.Name, v.Price, v.IsDefault))
            .ToListAsync(ct);

        var links = await db.Set<ItemModifierGroup>().AsNoTracking()
            .Where(l => l.MenuItemId == item.Id)
            .OrderBy(l => l.SortOrder).ThenBy(l => l.Id)
            .Select(l => new { l.ModifierGroupId, l.ModifierGroup.Name, l.ModifierGroup.MinSelect, l.ModifierGroup.MaxSelect, l.ModifierGroup.IsRequired })
            .ToListAsync(ct);

        var groupIds = links.Select(l => l.ModifierGroupId).ToList();

        var choices = groupIds.Count == 0
            ? []
            : await db.Set<Modifier>().AsNoTracking()
                .Where(m => groupIds.Contains(m.ModifierGroupId))
                .OrderBy(m => m.SortOrder).ThenBy(m => m.Name).ThenBy(m => m.Id)
                .Select(m => new { m.ModifierGroupId, m.Id, m.Name, m.NameUrdu, m.Price, m.IsDefault })
                .ToListAsync(ct);

        var groups = links
            .Select(l => new PosModifierGroupDto(
                l.ModifierGroupId,
                l.Name,
                l.MinSelect,
                l.MaxSelect,
                l.IsRequired,
                choices.Where(c => c.ModifierGroupId == l.ModifierGroupId)
                    .Select(c => new PosModifierDto(c.Id, c.Name, c.NameUrdu, c.Price, c.IsDefault))
                    .ToList()))
            .ToList();

        return new PosItemDetailDto(item.Id, item.Name, item.NameUrdu, item.BasePrice, item.IsOpenPrice, variants, groups);
    }
}

// ----- Reasons for a void or a cancel -----

[RequirePermission(Permissions.OrderView)]
public sealed record GetOrderReasonsQuery(string Type) : IRequest<IReadOnlyList<OrderReasonDto>>;

/// <summary>
/// New businesses get their reasons when they register. A business that was created before M09 has none yet,
/// so the standard ones are added here the first time they are asked for (the same list as at registration).
/// </summary>
internal sealed class GetOrderReasonsHandler(IApplicationDbContext db, ICurrentUser current)
    : IRequestHandler<GetOrderReasonsQuery, IReadOnlyList<OrderReasonDto>>
{
    public async Task<IReadOnlyList<OrderReasonDto>> HandleAsync(GetOrderReasonsQuery request, CancellationToken ct)
    {
        if (!Enum.TryParse<ReasonCodeReasonType>(request.Type, true, out var type) || type is not (ReasonCodeReasonType.Void or ReasonCodeReasonType.Cancel or ReasonCodeReasonType.Discount))
        {
            throw new RequestRejectedException("invalid_reason_type", "The reason type must be Void, Cancel or Discount.");
        }

        var tenantId = current.TenantId
            ?? throw new RequestRejectedException("no_tenant", "Reasons belong to a business.");

        var rows = await ReadAsync(type, ct);

        if (rows.Count == 0 && !await db.Set<ReasonCode>().AnyAsync(r => r.ReasonType == type, ct))
        {
            var order = 0;

            foreach (var reason in TenantDefaults.ReasonCodes.Where(r => r.Type == type))
            {
                db.Set<ReasonCode>().Add(new ReasonCode
                {
                    TenantId = tenantId,
                    ReasonType = type,
                    Name = reason.Name,
                    RequiresNote = reason.RequiresNote,
                    IsActive = true,
                    SortOrder = ++order,
                });
            }

            await db.SaveChangesAsync(ct);
            rows = await ReadAsync(type, ct);
        }

        return rows;
    }

    private async Task<List<OrderReasonDto>> ReadAsync(ReasonCodeReasonType type, CancellationToken ct) =>
        await db.Set<ReasonCode>().AsNoTracking()
            .Where(r => r.ReasonType == type && r.IsActive)
            .OrderBy(r => r.SortOrder).ThenBy(r => r.Name).ThenBy(r => r.Id)
            .Select(r => new OrderReasonDto(r.Id, r.Name, r.RequiresNote))
            .ToListAsync(ct);
}

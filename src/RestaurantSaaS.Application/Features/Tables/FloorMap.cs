using Microsoft.EntityFrameworkCore;
using RestaurantSaaS.Application.Abstractions;
using RestaurantSaaS.Application.Messaging;
using RestaurantSaaS.Application.Security;
using RestaurantSaaS.Contracts.Dtos;
using RestaurantSaaS.Domain.Entities;
using RestaurantSaaS.Domain.Security;

namespace RestaurantSaaS.Application.Features.Tables;

/// <summary>FR-M07-02: every table of the active floors of one branch, with its status and, when there is an open order, guests and start time.</summary>
[RequirePermission(Permissions.TableView)]
public sealed record GetFloorMapQuery(Guid BranchId) : IRequest<FloorMapDto>;

internal sealed class GetFloorMapHandler(IApplicationDbContext db) : IRequestHandler<GetFloorMapQuery, FloorMapDto>
{
    public async Task<FloorMapDto> HandleAsync(GetFloorMapQuery request, CancellationToken ct)
    {
        var floors = await db.Set<Floor>().AsNoTracking()
            .Where(f => f.BranchId == request.BranchId && f.IsActive)
            .OrderBy(f => f.SortOrder).ThenBy(f => f.Name).ThenBy(f => f.Id)
            .Select(f => new { f.Id, f.Name })
            .ToListAsync(ct);

        var tables = await db.Set<RestaurantTable>().AsNoTracking()
            .Where(t => t.BranchId == request.BranchId)
            .Select(t => new
            {
                t.Id,
                t.FloorId,
                t.TableNumber,
                t.Name,
                t.Capacity,
                t.Shape,
                t.Status,
                t.CurrentOrderId,
                GuestCount = t.CurrentOrder == null ? (int?)null : t.CurrentOrder.GuestCount,
                OpenedAt = t.CurrentOrder == null ? (DateTime?)null : t.CurrentOrder.OpenedAt,
            })
            .ToListAsync(ct);

        var result = floors
            .Select(f => new FloorMapFloorDto(
                f.Id,
                f.Name,
                tables
                    .Where(t => t.FloorId == f.Id)
                    .OrderBy(t => t.TableNumber, Comparer<string>.Create(TableRules.NumberCompare))
                    .Select(t => new FloorMapTableDto(
                        t.Id, t.TableNumber, t.Name, t.Capacity, t.Shape ?? TableRules.DefaultShape, t.Status.ToString(),
                        t.CurrentOrderId, t.GuestCount, t.OpenedAt))
                    .ToList()))
            .ToList();

        return new FloorMapDto(request.BranchId, result);
    }
}

using FluentValidation;
using Microsoft.EntityFrameworkCore;
using RestaurantSaaS.Application.Abstractions;
using RestaurantSaaS.Application.Common.Exceptions;
using RestaurantSaaS.Application.Features.Audit;
using RestaurantSaaS.Application.Messaging;
using RestaurantSaaS.Application.Security;
using RestaurantSaaS.Contracts.Dtos;
using RestaurantSaaS.Domain.Entities;
using RestaurantSaaS.Domain.Security;

namespace RestaurantSaaS.Application.Features.Tables;

// Floors of a branch (FR-M07-01). A floor holds tables; it can only be deleted when it holds none.

[RequirePermission(Permissions.TableView)]
public sealed record GetFloorsQuery(Guid? BranchId) : IRequest<IReadOnlyList<FloorDto>>;

internal sealed class GetFloorsHandler(IApplicationDbContext db) : IRequestHandler<GetFloorsQuery, IReadOnlyList<FloorDto>>
{
    public async Task<IReadOnlyList<FloorDto>> HandleAsync(GetFloorsQuery request, CancellationToken ct)
    {
        var floorQuery = db.Set<Floor>().AsNoTracking();
        var tableQuery = db.Set<RestaurantTable>().AsNoTracking();

        if (request.BranchId is { } branchId)
        {
            floorQuery = floorQuery.Where(f => f.BranchId == branchId);
            tableQuery = tableQuery.Where(t => t.BranchId == branchId);
        }

        var floors = await floorQuery
            .OrderBy(f => f.SortOrder).ThenBy(f => f.Name).ThenBy(f => f.Id)
            .Select(f => new { f.Id, f.BranchId, f.Name, f.SortOrder, f.IsActive })
            .ToListAsync(ct);

        var counts = await tableQuery
            .GroupBy(t => t.FloorId)
            .Select(g => new { FloorId = g.Key, Count = g.Count() })
            .ToListAsync(ct);

        var countByFloor = counts.ToDictionary(c => c.FloorId, c => c.Count);

        return floors
            .Select(f => new FloorDto(f.Id, f.BranchId, f.Name, f.SortOrder, f.IsActive, countByFloor.GetValueOrDefault(f.Id)))
            .ToList();
    }
}

[RequirePermission(Permissions.TableManage)]
public sealed record SaveFloorCommand(Guid? Id, Guid BranchId, string Name, int SortOrder, bool IsActive) : IRequest<Guid>;

internal sealed class SaveFloorValidator : AbstractValidator<SaveFloorCommand>
{
    public SaveFloorValidator()
    {
        RuleFor(x => x.BranchId).NotEmpty();
        RuleFor(x => x.Name).NotEmpty().MaximumLength(200);
        RuleFor(x => x.SortOrder).InclusiveBetween(0, 100_000);
    }
}

internal sealed class SaveFloorHandler(IApplicationDbContext db, ICurrentUser current, AuditTrail audit)
    : IRequestHandler<SaveFloorCommand, Guid>
{
    public async Task<Guid> HandleAsync(SaveFloorCommand request, CancellationToken ct)
    {
        var tenantId = current.TenantId
            ?? throw new RequestRejectedException("no_tenant", "Floors belong to a business.");

        var name = request.Name.Trim();
        var isNew = request.Id is null;

        if (!await db.Branches.AnyAsync(b => b.Id == request.BranchId, ct))
        {
            throw new RequestRejectedException("branch_not_found", "The branch does not exist.");
        }

        if (await db.Set<Floor>().AnyAsync(f => f.BranchId == request.BranchId && f.Name == name && f.Id != request.Id, ct))
        {
            throw new RequestRejectedException("floor_exists", "This branch already has a floor with this name.");
        }

        Floor floor;

        if (isNew)
        {
            var last = await db.Set<Floor>().Where(f => f.BranchId == request.BranchId).Select(f => (int?)f.SortOrder).MaxAsync(ct) ?? 0;

            floor = new Floor { TenantId = tenantId, BranchId = request.BranchId, SortOrder = request.SortOrder > 0 ? request.SortOrder : last + 1 };
            db.Set<Floor>().Add(floor);
        }
        else
        {
            floor = await db.Set<Floor>().FirstOrDefaultAsync(f => f.Id == request.Id, ct)
                ?? throw new RequestRejectedException("floor_not_found", "The floor does not exist.");

            if (floor.BranchId != request.BranchId)
            {
                throw new RequestRejectedException("floor_branch_locked", "The branch of a floor cannot be changed.");
            }

            if (request.SortOrder > 0)
            {
                floor.SortOrder = request.SortOrder;
            }
        }

        floor.Name = name;
        floor.IsActive = request.IsActive;

        audit.Add(
            isNew ? "tables.floor.created" : "tables.floor.updated",
            "Floor",
            floor.Id,
            newValues: new { floor.Name, floor.IsActive },
            branchId: floor.BranchId);

        await db.SaveChangesAsync(ct);
        return floor.Id;
    }
}

[RequirePermission(Permissions.TableManage)]
public sealed record DeleteFloorCommand(Guid Id) : IRequest<bool>;

internal sealed class DeleteFloorHandler(IApplicationDbContext db, AuditTrail audit) : IRequestHandler<DeleteFloorCommand, bool>
{
    public async Task<bool> HandleAsync(DeleteFloorCommand request, CancellationToken ct)
    {
        var floor = await db.Set<Floor>().FirstOrDefaultAsync(f => f.Id == request.Id, ct)
            ?? throw new RequestRejectedException("floor_not_found", "The floor does not exist.");

        if (await db.Set<RestaurantTable>().AnyAsync(t => t.FloorId == floor.Id, ct))
        {
            throw new RequestRejectedException("floor_has_tables", "This floor still has tables. Delete or move them first, or switch the floor off.");
        }

        db.Set<Floor>().Remove(floor);
        audit.Add("tables.floor.deleted", "Floor", floor.Id, oldValues: new { floor.Name }, branchId: floor.BranchId);

        await db.SaveChangesAsync(ct);
        return true;
    }
}

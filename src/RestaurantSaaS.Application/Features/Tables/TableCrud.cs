using FluentValidation;
using Microsoft.EntityFrameworkCore;
using RestaurantSaaS.Application.Abstractions;
using RestaurantSaaS.Application.Common.Exceptions;
using RestaurantSaaS.Application.Features.Audit;
using RestaurantSaaS.Application.Features.Onboarding;
using RestaurantSaaS.Application.Features.Settings;
using RestaurantSaaS.Application.Messaging;
using RestaurantSaaS.Application.Security;
using RestaurantSaaS.Contracts.Dtos;
using RestaurantSaaS.Domain.Entities;
using RestaurantSaaS.Domain.Enums;
using RestaurantSaaS.Domain.Security;

namespace RestaurantSaaS.Application.Features.Tables;

// Tables of a branch (FR-M07-01): number, name, capacity and shape. The status is not edited here.

[RequirePermission(Permissions.TableView)]
public sealed record GetTablesQuery(Guid? BranchId) : IRequest<IReadOnlyList<TableDto>>;

internal sealed class GetTablesHandler(IApplicationDbContext db) : IRequestHandler<GetTablesQuery, IReadOnlyList<TableDto>>
{
    public async Task<IReadOnlyList<TableDto>> HandleAsync(GetTablesQuery request, CancellationToken ct)
    {
        var query = db.Set<RestaurantTable>().AsNoTracking();

        if (request.BranchId is { } branchId)
        {
            query = query.Where(t => t.BranchId == branchId);
        }

        var rows = await query
            .Select(t => new
            {
                t.Id,
                t.BranchId,
                t.FloorId,
                FloorName = t.Floor.Name,
                FloorOrder = t.Floor.SortOrder,
                t.TableNumber,
                t.Name,
                t.Capacity,
                t.Shape,
                t.Status,
                t.CurrentOrderId,
            })
            .ToListAsync(ct);

        return rows
            .OrderBy(r => r.FloorOrder).ThenBy(r => r.FloorName)
            .ThenBy(r => r.TableNumber, Comparer<string>.Create(TableRules.NumberCompare))
            .Select(r => new TableDto(
                r.Id, r.BranchId, r.FloorId, r.FloorName, r.TableNumber, r.Name, r.Capacity,
                r.Shape ?? TableRules.DefaultShape, r.Status.ToString(), r.CurrentOrderId))
            .ToList();
    }
}

[RequirePermission(Permissions.TableManage)]
public sealed record SaveTableCommand(
    Guid? Id,
    Guid BranchId,
    Guid FloorId,
    string TableNumber,
    string? Name,
    int Capacity,
    string Shape) : IRequest<Guid>;

internal sealed class SaveTableValidator : AbstractValidator<SaveTableCommand>
{
    public SaveTableValidator()
    {
        RuleFor(x => x.BranchId).NotEmpty();
        RuleFor(x => x.FloorId).NotEmpty().WithMessage("Choose a floor.");
        RuleFor(x => x.TableNumber).NotEmpty().MaximumLength(20);
        RuleFor(x => x.Name).MaximumLength(200);
        RuleFor(x => x.Capacity).InclusiveBetween(1, TableRules.MaxCapacity).WithMessage("Seats must be between 1 and 100.");
        RuleFor(x => x.Shape).Must(TableRules.IsShape).WithMessage("Shape must be Square, Round or Rectangle.");
    }
}

internal sealed class SaveTableHandler(IApplicationDbContext db, ICurrentUser current, IClock clock, AuditTrail audit)
    : IRequestHandler<SaveTableCommand, Guid>
{
    public async Task<Guid> HandleAsync(SaveTableCommand request, CancellationToken ct)
    {
        var tenantId = current.TenantId
            ?? throw new RequestRejectedException("no_tenant", "Tables belong to a business.");

        var number = request.TableNumber.Trim();
        var isNew = request.Id is null;

        var floor = await db.Set<Floor>().AsNoTracking().FirstOrDefaultAsync(f => f.Id == request.FloorId, ct)
            ?? throw new RequestRejectedException("floor_not_found", "The floor does not exist.");

        if (floor.BranchId != request.BranchId)
        {
            throw new RequestRejectedException("floor_branch_mismatch", "This floor belongs to another branch.");
        }

        if (await db.Set<RestaurantTable>().AnyAsync(t => t.BranchId == request.BranchId && t.TableNumber == number && t.Id != request.Id, ct))
        {
            throw new RequestRejectedException("table_exists", "This branch already has a table with this number.");
        }

        RestaurantTable table;
        object? before = null;

        if (isNew)
        {
            table = new RestaurantTable { TenantId = tenantId, BranchId = request.BranchId, Status = TableStatus.Free };
            db.Set<RestaurantTable>().Add(table);
        }
        else
        {
            table = await db.Set<RestaurantTable>().FirstOrDefaultAsync(t => t.Id == request.Id, ct)
                ?? throw new RequestRejectedException("table_not_found", "The table does not exist.");

            if (table.BranchId != request.BranchId)
            {
                throw new RequestRejectedException("table_branch_locked", "The branch of a table cannot be changed.");
            }

            before = new { table.TableNumber, table.Name, table.Capacity, table.Shape, table.FloorId };
        }

        table.FloorId = request.FloorId;
        table.TableNumber = number;
        table.Name = TableRules.Clean(request.Name);
        table.Capacity = request.Capacity;
        table.Shape = request.Shape;

        // Onboarding: the "tables" step ticks itself when the first table is saved.
        await OnboardingTick.DoneAsync(db, tenantId, current.UserId, clock.UtcNow, OnboardingSteps.TablesKey, ct);

        audit.Add(
            isNew ? "tables.table.created" : "tables.table.updated",
            "RestaurantTable",
            table.Id,
            oldValues: before,
            newValues: new { table.TableNumber, table.Name, table.Capacity, table.Shape, table.FloorId },
            branchId: table.BranchId);

        await db.SaveChangesAsync(ct);
        return table.Id;
    }
}

/// <summary>Adds many tables at once, for example T1 to T10 with the same seats. Existing numbers are skipped.</summary>
[RequirePermission(Permissions.TableManage)]
public sealed record AddTablesCommand(Guid BranchId, Guid FloorId, string? Prefix, int From, int Count, int Capacity, string Shape)
    : IRequest<AddTablesResultDto>;

internal sealed class AddTablesValidator : AbstractValidator<AddTablesCommand>
{
    public AddTablesValidator()
    {
        RuleFor(x => x.BranchId).NotEmpty();
        RuleFor(x => x.FloorId).NotEmpty().WithMessage("Choose a floor.");
        RuleFor(x => x.Prefix).MaximumLength(10);
        RuleFor(x => x.From).InclusiveBetween(0, 99_999);
        RuleFor(x => x.Count).InclusiveBetween(1, 100).WithMessage("You can add 1 to 100 tables at a time.");
        RuleFor(x => x.Capacity).InclusiveBetween(1, TableRules.MaxCapacity).WithMessage("Seats must be between 1 and 100.");
        RuleFor(x => x.Shape).Must(TableRules.IsShape).WithMessage("Shape must be Square, Round or Rectangle.");
    }
}

internal sealed class AddTablesHandler(IApplicationDbContext db, ICurrentUser current, IClock clock, AuditTrail audit)
    : IRequestHandler<AddTablesCommand, AddTablesResultDto>
{
    public async Task<AddTablesResultDto> HandleAsync(AddTablesCommand request, CancellationToken ct)
    {
        var tenantId = current.TenantId
            ?? throw new RequestRejectedException("no_tenant", "Tables belong to a business.");

        var floor = await db.Set<Floor>().AsNoTracking().FirstOrDefaultAsync(f => f.Id == request.FloorId, ct)
            ?? throw new RequestRejectedException("floor_not_found", "The floor does not exist.");

        if (floor.BranchId != request.BranchId)
        {
            throw new RequestRejectedException("floor_branch_mismatch", "This floor belongs to another branch.");
        }

        var prefix = (request.Prefix ?? string.Empty).Trim();
        var wanted = Enumerable.Range(request.From, request.Count).Select(n => prefix + n).ToList();

        if (wanted.Any(w => w.Length > 20))
        {
            throw new RequestRejectedException("table_number_long", "A table number can have at most 20 characters.");
        }

        var existing = (await db.Set<RestaurantTable>().AsNoTracking()
                .Where(t => t.BranchId == request.BranchId && wanted.Contains(t.TableNumber))
                .Select(t => t.TableNumber)
                .ToListAsync(ct))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var created = 0;

        foreach (var number in wanted.Where(w => !existing.Contains(w)))
        {
            db.Set<RestaurantTable>().Add(new RestaurantTable
            {
                TenantId = tenantId,
                BranchId = request.BranchId,
                FloorId = request.FloorId,
                TableNumber = number,
                Capacity = request.Capacity,
                Shape = request.Shape,
                Status = TableStatus.Free,
            });
            created++;
        }

        if (created > 0)
        {
            await OnboardingTick.DoneAsync(db, tenantId, current.UserId, clock.UtcNow, OnboardingSteps.TablesKey, ct);

            audit.Add(
                "tables.table.bulk_created",
                "Floor",
                floor.Id,
                newValues: new { Floor = floor.Name, Created = created, First = wanted[0], Last = wanted[^1], request.Capacity },
                branchId: request.BranchId);

            await db.SaveChangesAsync(ct);
        }

        return new AddTablesResultDto(created, wanted.Count - created);
    }
}

[RequirePermission(Permissions.TableManage)]
public sealed record DeleteTableCommand(Guid Id) : IRequest<bool>;

internal sealed class DeleteTableHandler(IApplicationDbContext db, AuditTrail audit) : IRequestHandler<DeleteTableCommand, bool>
{
    public async Task<bool> HandleAsync(DeleteTableCommand request, CancellationToken ct)
    {
        var table = await db.Set<RestaurantTable>().FirstOrDefaultAsync(t => t.Id == request.Id, ct)
            ?? throw new RequestRejectedException("table_not_found", "The table does not exist.");

        if (table.Status != TableStatus.Free || table.CurrentOrderId is not null)
        {
            throw new RequestRejectedException("table_in_use", "This table is in use. It can be deleted when it is Free and has no open order.");
        }

        db.Set<RestaurantTable>().Remove(table);
        audit.Add("tables.table.deleted", "RestaurantTable", table.Id, oldValues: new { table.TableNumber, table.Name }, branchId: table.BranchId);

        await db.SaveChangesAsync(ct);
        return true;
    }
}

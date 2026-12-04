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

namespace RestaurantSaaS.Application.Features.Menu;

// Kitchen stations. A station belongs to one branch. An item points to one station; routing of kitchen
// tickets to printers and screens comes with M10 and M14. Printer and KDS settings are not edited here.

[RequirePermission(Permissions.MenuView)]
public sealed record GetStationsQuery : IRequest<IReadOnlyList<StationDto>>;

internal sealed class GetStationsHandler(IApplicationDbContext db)
    : IRequestHandler<GetStationsQuery, IReadOnlyList<StationDto>>
{
    public async Task<IReadOnlyList<StationDto>> HandleAsync(GetStationsQuery request, CancellationToken ct)
    {
        var branches = await db.Branches.AsNoTracking().Select(b => new { b.Id, b.Name }).ToListAsync(ct);
        var branchNames = branches.ToDictionary(b => b.Id, b => b.Name);

        var stations = await db.Set<Station>().AsNoTracking()
            .OrderBy(s => s.SortOrder).ThenBy(s => s.Name).ThenBy(s => s.Id)
            .ToListAsync(ct);

        return stations
            .Select(s => new StationDto(s.Id, s.BranchId, branchNames.GetValueOrDefault(s.BranchId, string.Empty), s.Name, s.NameUrdu, s.SortOrder))
            .OrderBy(s => s.BranchName).ThenBy(s => s.SortOrder).ThenBy(s => s.Name)
            .ToList();
    }
}

[RequirePermission(Permissions.MenuManage)]
public sealed record SaveStationCommand(Guid? Id, Guid BranchId, string Name, string? NameUrdu, int SortOrder) : IRequest<Guid>;

internal sealed class SaveStationValidator : AbstractValidator<SaveStationCommand>
{
    public SaveStationValidator()
    {
        RuleFor(x => x.BranchId).NotEmpty();
        RuleFor(x => x.Name).NotEmpty().MaximumLength(200);
        RuleFor(x => x.NameUrdu).MaximumLength(200);
        RuleFor(x => x.SortOrder).InclusiveBetween(0, 100_000);
    }
}

internal sealed class SaveStationHandler(IApplicationDbContext db, ICurrentUser current, AuditTrail audit)
    : IRequestHandler<SaveStationCommand, Guid>
{
    public async Task<Guid> HandleAsync(SaveStationCommand request, CancellationToken ct)
    {
        var tenantId = current.TenantId
            ?? throw new RequestRejectedException("no_tenant", "Stations belong to a business.");

        var name = request.Name.Trim();
        var isNew = request.Id is null;

        if (!await db.Branches.AnyAsync(b => b.Id == request.BranchId, ct))
        {
            throw new RequestRejectedException("branch_not_found", "The branch does not exist.");
        }

        if (await db.Set<Station>().AnyAsync(s => s.BranchId == request.BranchId && s.Name == name && s.Id != request.Id, ct))
        {
            throw new RequestRejectedException("station_exists", "This branch already has a station with this name.");
        }

        Station station;

        if (isNew)
        {
            var last = await db.Set<Station>().Where(s => s.BranchId == request.BranchId).Select(s => (int?)s.SortOrder).MaxAsync(ct) ?? 0;

            station = new Station { TenantId = tenantId, BranchId = request.BranchId, SortOrder = request.SortOrder > 0 ? request.SortOrder : last + 1 };
            db.Set<Station>().Add(station);
        }
        else
        {
            station = await db.Set<Station>().FirstOrDefaultAsync(s => s.Id == request.Id, ct)
                ?? throw new RequestRejectedException("station_not_found", "The station does not exist.");

            if (station.BranchId != request.BranchId)
            {
                throw new RequestRejectedException("station_branch_locked", "The branch of a station cannot be changed.");
            }

            if (request.SortOrder > 0)
            {
                station.SortOrder = request.SortOrder;
            }
        }

        station.Name = name;
        station.NameUrdu = MenuRules.Clean(request.NameUrdu);

        audit.Add(
            isNew ? "menu.station.created" : "menu.station.updated",
            "Station",
            station.Id,
            newValues: new { station.Name },
            branchId: station.BranchId);

        await db.SaveChangesAsync(ct);
        return station.Id;
    }
}

[RequirePermission(Permissions.MenuManage)]
public sealed record DeleteStationCommand(Guid Id) : IRequest<bool>;

internal sealed class DeleteStationHandler(IApplicationDbContext db, AuditTrail audit)
    : IRequestHandler<DeleteStationCommand, bool>
{
    public async Task<bool> HandleAsync(DeleteStationCommand request, CancellationToken ct)
    {
        var station = await db.Set<Station>().FirstOrDefaultAsync(s => s.Id == request.Id, ct)
            ?? throw new RequestRejectedException("station_not_found", "The station does not exist.");

        if (await db.Set<MenuItem>().AnyAsync(i => i.StationId == station.Id, ct))
        {
            throw new RequestRejectedException("station_in_use", "Items use this station. Choose another station for them first.");
        }

        db.Set<Station>().Remove(station);
        audit.Add("menu.station.deleted", "Station", station.Id, oldValues: new { station.Name }, branchId: station.BranchId);

        await db.SaveChangesAsync(ct);
        return true;
    }
}

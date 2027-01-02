using FluentValidation;
using Microsoft.EntityFrameworkCore;
using RestaurantSaaS.Application.Abstractions;
using RestaurantSaaS.Application.Common.Exceptions;
using RestaurantSaaS.Application.Features.Audit;
using RestaurantSaaS.Application.Features.Billing;
using RestaurantSaaS.Application.Features.Orders;
using RestaurantSaaS.Application.Features.Settings;
using RestaurantSaaS.Application.Messaging;
using RestaurantSaaS.Application.Security;
using RestaurantSaaS.Contracts.Dtos;
using RestaurantSaaS.Domain.Entities;
using RestaurantSaaS.Domain.Enums;
using RestaurantSaaS.Domain.Security;

namespace RestaurantSaaS.Application.Features.Cash;

// FR-M15-01 to FR-M15-03. Rules: one open shift per cashier and branch; no payment without an open shift;
// cash out cannot be more than the cash expected in the drawer.

[RequirePermission(Permissions.ShiftManage)]
public sealed record GetShiftOverviewQuery(Guid BranchId) : IRequest<ShiftOverviewDto>;

[RequirePermission(Permissions.SettingsManage)]
public sealed record SetUseShiftsCommand(bool Enabled) : IRequest<bool>;

[RequirePermission(Permissions.ShiftManage)]
public sealed record OpenShiftCommand(OpenShiftRequest Request) : IRequest<bool>;

[RequirePermission(Permissions.ShiftManage)]
public sealed record AddCashMovementCommand(CashMovementRequest Request) : IRequest<bool>;

[RequirePermission(Permissions.ShiftManage)]
public sealed record CloseShiftCommand(CloseShiftRequest Request) : IRequest<ShiftDto>;

[RequirePermission(Permissions.DayClose)]
public sealed record CloseCashierShiftCommand(CloseShiftRequest Request) : IRequest<ShiftDto>;

internal sealed class OpenShiftValidator : AbstractValidator<OpenShiftCommand>
{
    public OpenShiftValidator()
    {
        RuleFor(x => x.Request.BranchId).NotEmpty();
        RuleFor(x => x.Request.ClientRequestId).NotEmpty();
        RuleFor(x => x.Request.OpeningCash).GreaterThanOrEqualTo(0m).LessThan(1_000_000_000m);
        RuleFor(x => x.Request.Notes).MaximumLength(500);
    }
}

internal sealed class AddCashMovementValidator : AbstractValidator<AddCashMovementCommand>
{
    public AddCashMovementValidator()
    {
        RuleFor(x => x.Request.BranchId).NotEmpty();
        RuleFor(x => x.Request.ClientRequestId).NotEmpty();
        RuleFor(x => x.Request.Amount).GreaterThan(0m).WithMessage("Enter an amount more than zero.").LessThan(1_000_000_000m);
        RuleFor(x => x.Request.Reason).NotEmpty().WithMessage("Enter the reason.").MaximumLength(500);
    }
}

internal sealed class CloseShiftValidator : AbstractValidator<CloseShiftCommand>
{
    public CloseShiftValidator()
    {
        RuleFor(x => x.Request.CountedCash).GreaterThanOrEqualTo(0m).LessThan(1_000_000_000m);
        RuleFor(x => x.Request.Notes).MaximumLength(500);
    }
}

internal sealed class CloseCashierShiftValidator : AbstractValidator<CloseCashierShiftCommand>
{
    public CloseCashierShiftValidator()
    {
        RuleFor(x => x.Request.CountedCash).GreaterThanOrEqualTo(0m).LessThan(1_000_000_000m);
        RuleFor(x => x.Request.Notes).MaximumLength(500);
    }
}

internal static class ShiftReader
{
    public static async Task<ShiftDto> ReadAsync(IApplicationDbContext db, Shift shift, CancellationToken ct)
    {
        var cash = await CashRules.ReadAsync(db, shift.Id, ct);

        var cashier = await db.Users.AsNoTracking()
            .Where(u => u.Id == shift.CashierId)
            .Select(u => u.FullName)
            .FirstOrDefaultAsync(ct) ?? "User";

        var movements = await db.Set<CashMovement>().AsNoTracking()
            .Where(m => m.ShiftId == shift.Id)
            .OrderBy(m => m.CreatedAt).ThenBy(m => m.Id)
            .Select(m => new
            {
                m.CreatedAt, m.MovementType, m.Amount, m.Reason,
                By = db.Users.Where(u => u.Id == m.PerformedBy).Select(u => u.FullName).FirstOrDefault(),
            })
            .ToListAsync(ct);

        var open = shift.Status == ShiftStatus.Open;

        return new ShiftDto(
            shift.Id, shift.ShiftNumber, cashier, shift.BusinessDate, Utc(shift.OpenedAt),
            shift.ClosedAt is { } closed ? Utc(closed) : null, open,
            shift.OpeningCash, cash.CashSales, cash.CashIn, cash.CashOut,
            open ? cash.Expected(shift.OpeningCash) : shift.ExpectedCash,
            shift.ClosingCash, shift.CashDifference,
            movements.Select(m => new CashMovementDto(
                Utc(m.CreatedAt), m.MovementType == CashMovementMovementType.CashIn, m.Amount, m.Reason, m.By ?? "User")).ToList());
    }

    private static DateTime Utc(DateTime value) => DateTime.SpecifyKind(value, DateTimeKind.Utc);
}

internal sealed class GetShiftOverviewHandler(IApplicationDbContext db, ICurrentUser current)
    : IRequestHandler<GetShiftOverviewQuery, ShiftOverviewDto>
{
    public async Task<ShiftOverviewDto> HandleAsync(GetShiftOverviewQuery request, CancellationToken ct)
    {
        var userId = current.UserId ?? throw new UnauthorizedException("unauthenticated", "Please sign in to continue.");
        var places = await BillingRules.PlacesAsync(db, current.TenantId ?? Guid.Empty, ct);
        var seeAll = current.IsSuperAdmin || current.HasPermission(Permissions.DayClose);

        var mine = await CashRules.OpenShiftOfAsync(db, request.BranchId, userId, ct);

        var others = seeAll
            ? await db.Set<Shift>().AsNoTracking()
                .Where(s => s.BranchId == request.BranchId && s.Status == ShiftStatus.Open && s.CashierId != userId)
                .OrderBy(s => s.OpenedAt)
                .ToListAsync(ct)
            : [];

        var recent = await db.Set<Shift>().AsNoTracking()
            .Where(s => s.BranchId == request.BranchId && s.Status == ShiftStatus.Closed && (seeAll || s.CashierId == userId))
            .OrderByDescending(s => s.OpenedAt)
            .Take(10)
            .ToListAsync(ct);

        var openList = new List<ShiftDto>();
        foreach (var shift in others)
        {
            openList.Add(await ShiftReader.ReadAsync(db, shift, ct));
        }

        var recentList = new List<ShiftDto>();
        foreach (var shift in recent)
        {
            recentList.Add(await ShiftReader.ReadAsync(db, shift, ct));
        }

        var usesShifts = await CashRules.UsesShiftsAsync(db, current.TenantId ?? Guid.Empty, ct);

        return new ShiftOverviewDto(usesShifts, places, mine is null ? null : await ShiftReader.ReadAsync(db, mine, ct), openList, recentList);
    }
}

internal sealed class OpenShiftHandler(
    IApplicationDbContext db,
    ICurrentUser current,
    IClock clock,
    NumberSequenceService numbers,
    AuditTrail audit) : IRequestHandler<OpenShiftCommand, bool>
{
    public async Task<bool> HandleAsync(OpenShiftCommand command, CancellationToken ct)
    {
        var request = command.Request;
        var userId = current.UserId ?? throw new UnauthorizedException("unauthenticated", "Please sign in to continue.");
        var tenantId = current.TenantId ?? throw new RequestRejectedException("no_tenant", "Shifts belong to a business.");
        var now = clock.UtcNow;

        // A double tap or a retry.
        if (await db.Set<Shift>().AnyAsync(s => s.ClientRequestId == request.ClientRequestId, ct))
        {
            return true;
        }

        if (await CashRules.OpenShiftOfAsync(db, request.BranchId, userId, ct) is not null)
        {
            throw new RequestRejectedException("shift_already_open", "You already have an open shift.");
        }

        if (!await db.Branches.AnyAsync(b => b.Id == request.BranchId, ct))
        {
            throw new RequestRejectedException("branch_not_found", "The branch does not exist.");
        }

        if (!await CashRules.UsesShiftsAsync(db, tenantId, ct))
        {
            throw new RequestRejectedException("shifts_off", "Shifts are turned off for this business.");
        }

        var places = await BillingRules.PlacesAsync(db, tenantId, ct);

        await CashRules.AddShiftAsync(
            db, numbers, audit, tenantId, request.BranchId, userId, now, Math.Round(request.OpeningCash, places),
            request.ClientRequestId, string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim(), ct);

        if (await OrderLoader.TrySaveAsync(db, ct) is not null)
        {
            throw CashRules.Changed();
        }

        return true;
    }
}

internal sealed class AddCashMovementHandler(IApplicationDbContext db, ICurrentUser current, IClock clock, AuditTrail audit)
    : IRequestHandler<AddCashMovementCommand, bool>
{
    public async Task<bool> HandleAsync(AddCashMovementCommand command, CancellationToken ct)
    {
        var request = command.Request;
        var userId = current.UserId ?? throw new UnauthorizedException("unauthenticated", "Please sign in to continue.");

        if (await db.Set<CashMovement>().AnyAsync(m => m.ClientRequestId == request.ClientRequestId, ct))
        {
            return true;
        }

        var shift = await CashRules.OpenShiftOfAsync(db, request.BranchId, userId, ct)
            ?? throw new RequestRejectedException("shift_required", "Open your shift first.");

        var places = await BillingRules.PlacesAsync(db, shift.TenantId, ct);
        var amount = Math.Round(request.Amount, places);

        if (amount <= 0m)
        {
            throw new RequestRejectedException("amount_invalid", "Enter an amount more than zero.");
        }

        var cash = await CashRules.ReadAsync(db, shift.Id, ct);
        var expected = cash.Expected(shift.OpeningCash);

        if (!request.IsCashIn && amount > expected)
        {
            throw new RequestRejectedException("not_enough_cash", "The drawer does not have this much cash.");
        }

        var movement = new CashMovement
        {
            TenantId = shift.TenantId,
            BranchId = shift.BranchId,
            ClientRequestId = request.ClientRequestId,
            ShiftId = shift.Id,
            MovementType = request.IsCashIn ? CashMovementMovementType.CashIn : CashMovementMovementType.CashOut,
            Amount = amount,
            Reason = request.Reason.Trim(),
            PerformedBy = userId,
        };

        db.Set<CashMovement>().Add(movement);

        // Changing the shift row too makes a close at the same moment fail and retry.
        shift.ExpectedCash = expected + (request.IsCashIn ? amount : -amount);
        CashRules.LogDrawer(db, shift, userId, clock.UtcNow, CashDrawerReason.CashMovement);
        audit.Add(
            request.IsCashIn ? "cash.in" : "cash.out", "CashMovement", movement.Id,
            newValues: new { shift.ShiftNumber, movement.Amount, movement.Reason }, branchId: shift.BranchId);

        if (await OrderLoader.TrySaveAsync(db, ct) is not null)
        {
            throw CashRules.Changed();
        }

        return true;
    }
}

internal static class ShiftCloser
{
    public static async Task<ShiftDto> CloseAsync(
        IApplicationDbContext db, AuditTrail audit, Shift shift, CloseShiftRequest request, Guid userId, DateTime now, CancellationToken ct)
    {
        if (shift.Status != ShiftStatus.Open)
        {
            throw new RequestRejectedException("shift_closed", "This shift is already closed.");
        }

        var places = await BillingRules.PlacesAsync(db, shift.TenantId, ct);
        var cash = await CashRules.ReadAsync(db, shift.Id, ct);

        shift.ExpectedCash = cash.Expected(shift.OpeningCash);
        shift.ClosingCash = Math.Round(request.CountedCash, places);
        shift.CashDifference = shift.ClosingCash - shift.ExpectedCash;
        shift.TotalSales = cash.Sales;
        shift.ClosedAt = now;
        shift.Status = ShiftStatus.Closed;
        shift.ApprovedBy = shift.CashierId == userId ? null : userId;

        if (!string.IsNullOrWhiteSpace(request.Notes))
        {
            shift.Notes = request.Notes.Trim();
        }

        audit.Add(
            "shift.closed", "Shift", shift.Id,
            newValues: new { shift.ShiftNumber, shift.ExpectedCash, shift.ClosingCash, shift.CashDifference },
            branchId: shift.BranchId);

        if (await OrderLoader.TrySaveAsync(db, ct) is not null)
        {
            throw CashRules.Changed();
        }

        return await ShiftReader.ReadAsync(db, shift, ct);
    }
}

internal sealed class CloseShiftHandler(IApplicationDbContext db, ICurrentUser current, IClock clock, AuditTrail audit)
    : IRequestHandler<CloseShiftCommand, ShiftDto>
{
    public async Task<ShiftDto> HandleAsync(CloseShiftCommand command, CancellationToken ct)
    {
        var userId = current.UserId ?? throw new UnauthorizedException("unauthenticated", "Please sign in to continue.");

        var shift = await db.Set<Shift>().FirstOrDefaultAsync(s => s.Id == command.Request.ShiftId && s.CashierId == userId, ct)
            ?? throw new RequestRejectedException("shift_not_found", "The shift does not exist.");

        return await ShiftCloser.CloseAsync(db, audit, shift, command.Request, userId, clock.UtcNow, ct);
    }
}

internal sealed class CloseCashierShiftHandler(IApplicationDbContext db, ICurrentUser current, IClock clock, AuditTrail audit)
    : IRequestHandler<CloseCashierShiftCommand, ShiftDto>
{
    public async Task<ShiftDto> HandleAsync(CloseCashierShiftCommand command, CancellationToken ct)
    {
        var userId = current.UserId ?? throw new UnauthorizedException("unauthenticated", "Please sign in to continue.");

        var shift = await db.Set<Shift>().FirstOrDefaultAsync(s => s.Id == command.Request.ShiftId, ct)
            ?? throw new RequestRejectedException("shift_not_found", "The shift does not exist.");

        return await ShiftCloser.CloseAsync(db, audit, shift, command.Request, userId, clock.UtcNow, ct);
    }
}

internal sealed class SetUseShiftsHandler(IApplicationDbContext db, ICurrentUser current, SettingStore settings, AuditTrail audit)
    : IRequestHandler<SetUseShiftsCommand, bool>
{
    public async Task<bool> HandleAsync(SetUseShiftsCommand request, CancellationToken ct)
    {
        var tenantId = current.TenantId ?? throw new RequestRejectedException("no_tenant", "This belongs to a business.");

        if (!request.Enabled && await db.Set<Shift>().AnyAsync(s => s.Status == ShiftStatus.Open, ct))
        {
            throw new RequestRejectedException("shifts_open", "Close all open shifts first, then turn shifts off.");
        }

        await settings.SetAsync(
            tenantId, null, SettingKeys.BusinessGroup, SettingKeys.UseShifts, request.Enabled ? "true" : "false", "bool", ct);

        audit.Add("business.use_shifts.updated", "Tenant", tenantId, newValues: new { request.Enabled });
        await db.SaveChangesAsync(ct);
        return true;
    }
}

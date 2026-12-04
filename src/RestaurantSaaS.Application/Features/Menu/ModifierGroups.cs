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

// FR-M06-03: modifier groups (spice level, extra toppings...) with their choices. One group can be used by many items.
// Compulsory group = IsRequired (the guest must choose at least MinSelect, and MinSelect is 1 or more).
// The stock link of a modifier (RawMaterialId) is not used before the inventory module.

[RequirePermission(Permissions.MenuView)]
public sealed record GetModifierGroupsQuery : IRequest<IReadOnlyList<ModifierGroupDto>>;

internal sealed class GetModifierGroupsHandler(IApplicationDbContext db)
    : IRequestHandler<GetModifierGroupsQuery, IReadOnlyList<ModifierGroupDto>>
{
    public async Task<IReadOnlyList<ModifierGroupDto>> HandleAsync(GetModifierGroupsQuery request, CancellationToken ct)
    {
        var groups = await db.Set<ModifierGroup>().AsNoTracking()
            .OrderBy(g => g.Name).ThenBy(g => g.Id)
            .ToListAsync(ct);

        var modifiers = await db.Set<Modifier>().AsNoTracking()
            .OrderBy(m => m.SortOrder).ThenBy(m => m.Name).ThenBy(m => m.Id)
            .ToListAsync(ct);

        var usage = await db.Set<ItemModifierGroup>().AsNoTracking()
            .GroupBy(l => l.ModifierGroupId)
            .Select(g => new { GroupId = g.Key, Count = g.Count() })
            .ToListAsync(ct);

        var usageById = usage.ToDictionary(u => u.GroupId, u => u.Count);
        var modifiersByGroup = modifiers.ToLookup(m => m.ModifierGroupId);

        return groups
            .Select(g => new ModifierGroupDto(
                g.Id,
                g.Name,
                g.MinSelect,
                g.MaxSelect,
                g.IsRequired,
                usageById.GetValueOrDefault(g.Id),
                modifiersByGroup[g.Id]
                    .Select(m => new ModifierDto(m.Id, m.Name, m.NameUrdu, m.Price, m.IsDefault, m.SortOrder))
                    .ToList()))
            .ToList();
    }
}

[RequirePermission(Permissions.MenuManage)]
public sealed record SaveModifierGroupCommand(
    Guid? Id,
    string Name,
    int MinSelect,
    int MaxSelect,
    bool IsRequired,
    IReadOnlyList<ModifierDto> Modifiers) : IRequest<Guid>;

internal sealed class SaveModifierGroupValidator : AbstractValidator<SaveModifierGroupCommand>
{
    public SaveModifierGroupValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(200);
        RuleFor(x => x.MinSelect).InclusiveBetween(0, 50);
        RuleFor(x => x.MaxSelect).InclusiveBetween(1, 50);

        RuleFor(x => x.MaxSelect)
            .Must((group, max) => max >= group.MinSelect)
            .WithMessage("The most choices cannot be less than the least choices.");

        RuleFor(x => x.MinSelect)
            .GreaterThanOrEqualTo(1)
            .When(x => x.IsRequired)
            .WithMessage("A required group must ask for at least 1 choice.");

        RuleFor(x => x.Modifiers).NotNull();

        When(x => x.Modifiers is not null, () =>
        {
            RuleFor(x => x.Modifiers)
                .Must(m => m.Count >= 1).WithMessage("Add at least one choice.")
                .Must(m => m.Count <= 50).WithMessage("A group can have at most 50 choices.");

            RuleForEach(x => x.Modifiers).ChildRules(modifier =>
            {
                modifier.RuleFor(m => m.Name).NotEmpty().MaximumLength(200);
                modifier.RuleFor(m => m.NameUrdu).MaximumLength(200);
                modifier.RuleFor(m => m.Price).InclusiveBetween(0m, MenuRules.MaxPrice);
            });

            RuleFor(x => x.Modifiers)
                .Must(m => m.Select(choice => (choice.Name ?? string.Empty).Trim().ToUpperInvariant()).Distinct().Count() == m.Count)
                .WithMessage("Two choices have the same name.");

            RuleFor(x => x.Modifiers)
                .Must((group, m) => m.Count >= group.MinSelect)
                .WithMessage("The group has fewer choices than the least choices asked for.");

            RuleFor(x => x.Modifiers)
                .Must((group, m) => m.Count(choice => choice.IsDefault) <= group.MaxSelect)
                .WithMessage("More choices are marked as default than the most choices allowed.");
        });
    }
}

internal sealed class SaveModifierGroupHandler(IApplicationDbContext db, ICurrentUser current, AuditTrail audit)
    : IRequestHandler<SaveModifierGroupCommand, Guid>
{
    public async Task<Guid> HandleAsync(SaveModifierGroupCommand request, CancellationToken ct)
    {
        var tenantId = current.TenantId
            ?? throw new RequestRejectedException("no_tenant", "A menu belongs to a business.");

        var name = request.Name.Trim();
        var isNew = request.Id is null;

        if (await db.Set<ModifierGroup>().AnyAsync(g => g.Name == name && g.Id != request.Id, ct))
        {
            throw new RequestRejectedException("modifier_group_exists", "A modifier group with this name already exists.");
        }

        ModifierGroup group;
        var oldModifiers = new List<Modifier>();
        object? before = null;

        if (isNew)
        {
            group = new ModifierGroup { TenantId = tenantId };
            db.Set<ModifierGroup>().Add(group);
        }
        else
        {
            group = await db.Set<ModifierGroup>().FirstOrDefaultAsync(g => g.Id == request.Id, ct)
                ?? throw new RequestRejectedException("modifier_group_not_found", "The modifier group does not exist.");

            oldModifiers = await db.Set<Modifier>().Where(m => m.ModifierGroupId == group.Id).ToListAsync(ct);
            before = new { group.Name, group.MinSelect, group.MaxSelect, group.IsRequired, Choices = oldModifiers.Count };
        }

        group.Name = name;
        group.MinSelect = request.MinSelect;
        group.MaxSelect = request.MaxSelect;
        group.IsRequired = request.IsRequired;

        var keep = new HashSet<Guid>();
        var rows = request.Modifiers.ToList();

        for (var index = 0; index < rows.Count; index++)
        {
            var row = rows[index];
            Modifier modifier;

            if (row.Id is { } modifierId)
            {
                modifier = oldModifiers.FirstOrDefault(m => m.Id == modifierId)
                    ?? throw new RequestRejectedException("modifier_not_found", "A choice of this group does not exist.");
            }
            else
            {
                modifier = new Modifier { TenantId = tenantId, ModifierGroupId = group.Id };
                db.Set<Modifier>().Add(modifier);
            }

            keep.Add(modifier.Id);
            modifier.Name = row.Name.Trim();
            modifier.NameUrdu = MenuRules.Clean(row.NameUrdu);
            modifier.Price = row.Price;
            modifier.IsDefault = row.IsDefault;
            modifier.SortOrder = index + 1;
        }

        foreach (var removed in oldModifiers.Where(m => !keep.Contains(m.Id)))
        {
            db.Set<Modifier>().Remove(removed);
        }

        audit.Add(
            isNew ? "menu.modifier_group.created" : "menu.modifier_group.updated",
            "ModifierGroup",
            group.Id,
            oldValues: before,
            newValues: new { group.Name, group.MinSelect, group.MaxSelect, group.IsRequired, Choices = rows.Count });

        await db.SaveChangesAsync(ct);
        return group.Id;
    }
}

[RequirePermission(Permissions.MenuManage)]
public sealed record DeleteModifierGroupCommand(Guid Id) : IRequest<bool>;

internal sealed class DeleteModifierGroupHandler(IApplicationDbContext db, AuditTrail audit)
    : IRequestHandler<DeleteModifierGroupCommand, bool>
{
    public async Task<bool> HandleAsync(DeleteModifierGroupCommand request, CancellationToken ct)
    {
        var group = await db.Set<ModifierGroup>().FirstOrDefaultAsync(g => g.Id == request.Id, ct)
            ?? throw new RequestRejectedException("modifier_group_not_found", "The modifier group does not exist.");

        if (await db.Set<ItemModifierGroup>().AnyAsync(l => l.ModifierGroupId == group.Id, ct))
        {
            throw new RequestRejectedException("modifier_group_in_use", "Items use this group. Remove it from the items first.");
        }

        var modifiers = await db.Set<Modifier>().Where(m => m.ModifierGroupId == group.Id).ToListAsync(ct);

        foreach (var modifier in modifiers)
        {
            db.Set<Modifier>().Remove(modifier);
        }

        db.Set<ModifierGroup>().Remove(group);
        audit.Add("menu.modifier_group.deleted", "ModifierGroup", group.Id, oldValues: new { group.Name });

        await db.SaveChangesAsync(ct);
        return true;
    }
}

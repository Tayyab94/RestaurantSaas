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

// FR-M06-01: categories with one level of sub-categories. A category that is switched off hides its items from the POS.

[RequirePermission(Permissions.MenuView)]
public sealed record GetMenuCategoriesQuery : IRequest<IReadOnlyList<MenuCategoryDto>>;

internal sealed class GetMenuCategoriesHandler(IApplicationDbContext db)
    : IRequestHandler<GetMenuCategoriesQuery, IReadOnlyList<MenuCategoryDto>>
{
    public async Task<IReadOnlyList<MenuCategoryDto>> HandleAsync(GetMenuCategoriesQuery request, CancellationToken ct)
    {
        var categories = await db.Set<MenuCategory>().AsNoTracking()
            .OrderBy(c => c.SortOrder).ThenBy(c => c.Name).ThenBy(c => c.Id)
            .ToListAsync(ct);

        var counts = await db.Set<MenuItem>().AsNoTracking()
            .GroupBy(i => i.CategoryId)
            .Select(g => new { CategoryId = g.Key, Count = g.Count() })
            .ToListAsync(ct);

        var countById = counts.ToDictionary(c => c.CategoryId, c => c.Count);
        var nameById = categories.ToDictionary(c => c.Id, c => c.Name);

        return categories
            .Select(c => new MenuCategoryDto(
                c.Id,
                c.ParentId,
                c.ParentId is { } parentId && nameById.TryGetValue(parentId, out var parentName) ? parentName : null,
                c.Name,
                c.NameUrdu,
                c.Code,
                c.ColorHex,
                c.SortOrder,
                c.IsActive,
                countById.GetValueOrDefault(c.Id)))
            .ToList();
    }
}

[RequirePermission(Permissions.MenuManage)]
public sealed record SaveMenuCategoryCommand(
    Guid? Id,
    Guid? ParentId,
    string Name,
    string? NameUrdu,
    string? Code,
    string? ColorHex,
    int SortOrder,
    bool IsActive) : IRequest<Guid>;

internal sealed class SaveMenuCategoryValidator : AbstractValidator<SaveMenuCategoryCommand>
{
    public SaveMenuCategoryValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(200);
        RuleFor(x => x.NameUrdu).MaximumLength(200);
        RuleFor(x => x.Code).MaximumLength(100);
        RuleFor(x => x.ColorHex).Must(MenuRules.IsHexColor).WithMessage("Use a colour like #D35400.");
        RuleFor(x => x.SortOrder).InclusiveBetween(0, 100_000);
    }
}

internal sealed class SaveMenuCategoryHandler(IApplicationDbContext db, ICurrentUser current, AuditTrail audit)
    : IRequestHandler<SaveMenuCategoryCommand, Guid>
{
    public async Task<Guid> HandleAsync(SaveMenuCategoryCommand request, CancellationToken ct)
    {
        var tenantId = current.TenantId
            ?? throw new RequestRejectedException("no_tenant", "A menu belongs to a business.");

        var name = request.Name.Trim();
        var isNew = request.Id is null;

        if (request.ParentId is { } parentId)
        {
            if (parentId == request.Id)
            {
                throw new RequestRejectedException("category_parent_self", "A category cannot be its own parent.");
            }

            var parent = await db.Set<MenuCategory>().AsNoTracking().FirstOrDefaultAsync(c => c.Id == parentId, ct)
                ?? throw new RequestRejectedException("category_parent_not_found", "The parent category does not exist.");

            if (parent.ParentId is not null)
            {
                throw new RequestRejectedException("category_too_deep", "Categories can have only one level of sub-categories.");
            }

            // A category that already has sub-categories cannot become a sub-category itself.
            if (!isNew && await db.Set<MenuCategory>().AnyAsync(c => c.ParentId == request.Id, ct))
            {
                throw new RequestRejectedException("category_too_deep", "This category has sub-categories, so it cannot be moved under another category.");
            }
        }

        if (await db.Set<MenuCategory>().AnyAsync(c => c.Name == name && c.ParentId == request.ParentId && c.Id != request.Id, ct))
        {
            throw new RequestRejectedException("category_exists", "A category with this name already exists here.");
        }

        MenuCategory category;

        if (isNew)
        {
            var last = await db.Set<MenuCategory>().Select(c => (int?)c.SortOrder).MaxAsync(ct) ?? 0;

            category = new MenuCategory { TenantId = tenantId, SortOrder = request.SortOrder > 0 ? request.SortOrder : last + 1 };
            db.Set<MenuCategory>().Add(category);
        }
        else
        {
            category = await db.Set<MenuCategory>().FirstOrDefaultAsync(c => c.Id == request.Id, ct)
                ?? throw new RequestRejectedException("category_not_found", "The category does not exist.");

            if (request.SortOrder > 0)
            {
                category.SortOrder = request.SortOrder;
            }
        }

        category.ParentId = request.ParentId;
        category.Name = name;
        category.NameUrdu = MenuRules.Clean(request.NameUrdu);
        category.Code = MenuRules.Clean(request.Code);
        category.ColorHex = MenuRules.Clean(request.ColorHex);
        category.IsActive = request.IsActive;

        audit.Add(
            isNew ? "menu.category.created" : "menu.category.updated",
            "MenuCategory",
            category.Id,
            newValues: new { category.Name, category.ParentId, category.IsActive });

        await db.SaveChangesAsync(ct);
        return category.Id;
    }
}

[RequirePermission(Permissions.MenuManage)]
public sealed record DeleteMenuCategoryCommand(Guid Id) : IRequest<bool>;

internal sealed class DeleteMenuCategoryHandler(IApplicationDbContext db, AuditTrail audit)
    : IRequestHandler<DeleteMenuCategoryCommand, bool>
{
    public async Task<bool> HandleAsync(DeleteMenuCategoryCommand request, CancellationToken ct)
    {
        var category = await db.Set<MenuCategory>().FirstOrDefaultAsync(c => c.Id == request.Id, ct)
            ?? throw new RequestRejectedException("category_not_found", "The category does not exist.");

        if (await db.Set<MenuCategory>().AnyAsync(c => c.ParentId == category.Id, ct))
        {
            throw new RequestRejectedException("category_has_children", "Delete or move the sub-categories first.");
        }

        if (await db.Set<MenuItem>().AnyAsync(i => i.CategoryId == category.Id, ct))
        {
            throw new RequestRejectedException("category_has_items", "This category has items. Move the items first, or turn the category off.");
        }

        db.Set<MenuCategory>().Remove(category);
        audit.Add("menu.category.deleted", "MenuCategory", category.Id, oldValues: new { category.Name });

        await db.SaveChangesAsync(ct);
        return true;
    }
}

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

namespace RestaurantSaaS.Application.Features.Customers;

// FR-M08-03: customer groups with an optional discount. The discount is stored here; the order module applies it later.

[RequirePermission(Permissions.CustomerView)]
public sealed record GetCustomerGroupsQuery : IRequest<IReadOnlyList<CustomerGroupDto>>;

internal sealed class GetCustomerGroupsHandler(IApplicationDbContext db) : IRequestHandler<GetCustomerGroupsQuery, IReadOnlyList<CustomerGroupDto>>
{
    public async Task<IReadOnlyList<CustomerGroupDto>> HandleAsync(GetCustomerGroupsQuery request, CancellationToken ct)
    {
        var groups = await db.Set<CustomerGroup>().AsNoTracking()
            .OrderBy(g => g.Name).ThenBy(g => g.Id)
            .Select(g => new { g.Id, g.Name, g.DiscountPercent, g.CreditAllowed })
            .ToListAsync(ct);

        var counts = await db.Set<Customer>().AsNoTracking()
            .Where(c => c.GroupId != null)
            .GroupBy(c => c.GroupId)
            .Select(g => new { GroupId = g.Key, Count = g.Count() })
            .ToListAsync(ct);

        var countByGroup = counts.Where(c => c.GroupId is not null).ToDictionary(c => c.GroupId!.Value, c => c.Count);

        return groups
            .Select(g => new CustomerGroupDto(g.Id, g.Name, g.DiscountPercent, g.CreditAllowed, countByGroup.GetValueOrDefault(g.Id)))
            .ToList();
    }
}

[RequirePermission(Permissions.CustomerManage)]
public sealed record SaveCustomerGroupCommand(Guid? Id, string Name, decimal? DiscountPercent, bool CreditAllowed) : IRequest<Guid>;

internal sealed class SaveCustomerGroupValidator : AbstractValidator<SaveCustomerGroupCommand>
{
    public SaveCustomerGroupValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(200);
        RuleFor(x => x.DiscountPercent).InclusiveBetween(0m, 100m).When(x => x.DiscountPercent is not null)
            .WithMessage("The discount must be between 0 and 100 percent.");
    }
}

internal sealed class SaveCustomerGroupHandler(IApplicationDbContext db, ICurrentUser current, AuditTrail audit)
    : IRequestHandler<SaveCustomerGroupCommand, Guid>
{
    public async Task<Guid> HandleAsync(SaveCustomerGroupCommand request, CancellationToken ct)
    {
        var tenantId = current.TenantId
            ?? throw new RequestRejectedException("no_tenant", "Customer groups belong to a business.");

        var name = request.Name.Trim();
        var isNew = request.Id is null;

        if (await db.Set<CustomerGroup>().AnyAsync(g => g.Name == name && g.Id != request.Id, ct))
        {
            throw new RequestRejectedException("group_exists", "A customer group with this name already exists.");
        }

        CustomerGroup group;

        if (isNew)
        {
            group = new CustomerGroup { TenantId = tenantId };
            db.Set<CustomerGroup>().Add(group);
        }
        else
        {
            group = await db.Set<CustomerGroup>().FirstOrDefaultAsync(g => g.Id == request.Id, ct)
                ?? throw new RequestRejectedException("group_not_found", "The customer group does not exist.");
        }

        var before = isNew ? null : new { group.Name, group.DiscountPercent, group.CreditAllowed };

        group.Name = name;
        group.DiscountPercent = request.DiscountPercent is { } percent and > 0 ? percent : null;
        group.CreditAllowed = request.CreditAllowed;

        audit.Add(
            isNew ? "customers.group.created" : "customers.group.updated",
            "CustomerGroup",
            group.Id,
            oldValues: before,
            newValues: new { group.Name, group.DiscountPercent, group.CreditAllowed });

        await db.SaveChangesAsync(ct);
        return group.Id;
    }
}

[RequirePermission(Permissions.CustomerManage)]
public sealed record DeleteCustomerGroupCommand(Guid Id) : IRequest<bool>;

internal sealed class DeleteCustomerGroupHandler(IApplicationDbContext db, AuditTrail audit) : IRequestHandler<DeleteCustomerGroupCommand, bool>
{
    public async Task<bool> HandleAsync(DeleteCustomerGroupCommand request, CancellationToken ct)
    {
        var group = await db.Set<CustomerGroup>().FirstOrDefaultAsync(g => g.Id == request.Id, ct)
            ?? throw new RequestRejectedException("group_not_found", "The customer group does not exist.");

        if (await db.Set<Customer>().AnyAsync(c => c.GroupId == group.Id, ct))
        {
            throw new RequestRejectedException("group_has_customers", "This group still has customers. Move them to another group first.");
        }

        db.Set<CustomerGroup>().Remove(group);
        audit.Add("customers.group.deleted", "CustomerGroup", group.Id, oldValues: new { group.Name });

        await db.SaveChangesAsync(ct);
        return true;
    }
}

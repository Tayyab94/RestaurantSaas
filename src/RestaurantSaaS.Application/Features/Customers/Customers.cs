using FluentValidation;
using Microsoft.EntityFrameworkCore;
using RestaurantSaaS.Application.Abstractions;
using RestaurantSaaS.Application.Common;
using RestaurantSaaS.Application.Common.Exceptions;
using RestaurantSaaS.Application.Common.Paging;
using RestaurantSaaS.Application.Features.Audit;
using RestaurantSaaS.Application.Messaging;
using RestaurantSaaS.Application.Security;
using RestaurantSaaS.Contracts.Dtos;
using RestaurantSaaS.Contracts.Paging;
using RestaurantSaaS.Domain.Entities;
using RestaurantSaaS.Domain.Security;

namespace RestaurantSaaS.Application.Features.Customers;

// FR-M08-01, FR-M08-02: customers with phones, email, notes and addresses; search and lookup by phone.
// A customer with orders, a balance, an advance or points is never deleted: it is blocked instead.

// ----- List -----

[RequirePermission(Permissions.CustomerView)]
public sealed record GetCustomersPageQuery(PageRequest Page, Guid? GroupId, string? Status) : IRequest<PagedResult<CustomerListItemDto>>;

internal sealed class GetCustomersPageHandler(IApplicationDbContext db)
    : IRequestHandler<GetCustomersPageQuery, PagedResult<CustomerListItemDto>>
{
    public async Task<PagedResult<CustomerListItemDto>> HandleAsync(GetCustomersPageQuery request, CancellationToken ct)
    {
        var page = request.Page;
        var query = CustomerRules.ApplySearch(db.Set<Customer>().AsNoTracking(), page.Search);

        if (request.GroupId is { } groupId)
        {
            query = query.Where(c => c.GroupId == groupId);
        }

        query = (request.Status?.Trim().ToLowerInvariant()) switch
        {
            null or "" or "all" => query,
            "active" => query.Where(c => !c.IsBlocked),
            "blocked" => query.Where(c => c.IsBlocked),
            _ => throw new RequestRejectedException("invalid_status", $"The status '{request.Status}' is not allowed."),
        };

        query = (page.Sort?.ToLowerInvariant(), page.Desc) switch
        {
            (null, _) => query.OrderBy(c => c.Name).ThenBy(c => c.Id),
            ("name", false) => query.OrderBy(c => c.Name).ThenBy(c => c.Id),
            ("name", true) => query.OrderByDescending(c => c.Name).ThenByDescending(c => c.Id),
            ("code", false) => query.OrderBy(c => c.Code).ThenBy(c => c.Id),
            ("code", true) => query.OrderByDescending(c => c.Code).ThenByDescending(c => c.Id),
            ("phone", false) => query.OrderBy(c => c.Phone).ThenBy(c => c.Id),
            ("phone", true) => query.OrderByDescending(c => c.Phone).ThenByDescending(c => c.Id),
            ("lastorder", false) => query.OrderBy(c => c.LastOrderAt).ThenBy(c => c.Id),
            ("lastorder", true) => query.OrderByDescending(c => c.LastOrderAt).ThenByDescending(c => c.Id),
            _ => throw new RequestRejectedException("invalid_sort", $"Sorting by '{page.Sort}' is not allowed."),
        };

        return await query
            .Select(c => new CustomerListItemDto(
                c.Id,
                c.Code,
                c.Name,
                c.Phone,
                c.Phone2,
                c.GroupId,
                c.Group != null ? c.Group.Name : null,
                c.IsBlocked,
                c.LastOrderAt,
                db.Set<CustomerAddress>().Count(a => a.CustomerId == c.Id)))
            .ToPagedResultAsync(page, ct);
    }
}

// ----- One customer -----

[RequirePermission(Permissions.CustomerView)]
public sealed record GetCustomerQuery(Guid Id) : IRequest<CustomerDto>;

internal sealed class GetCustomerHandler(IApplicationDbContext db) : IRequestHandler<GetCustomerQuery, CustomerDto>
{
    public async Task<CustomerDto> HandleAsync(GetCustomerQuery request, CancellationToken ct)
    {
        var customer = await db.Set<Customer>().AsNoTracking()
            .Where(c => c.Id == request.Id)
            .Select(c => new
            {
                c.Id,
                c.Code,
                c.Name,
                c.Phone,
                c.Phone2,
                c.Email,
                c.GroupId,
                GroupName = c.Group != null ? c.Group.Name : null,
                c.Birthday,
                c.Notes,
                c.IsBlocked,
                c.LastOrderAt,
            })
            .FirstOrDefaultAsync(ct)
            ?? throw new RequestRejectedException("customer_not_found", "The customer does not exist.");

        var addresses = await db.Set<CustomerAddress>().AsNoTracking()
            .Where(a => a.CustomerId == customer.Id)
            .OrderByDescending(a => a.IsDefault).ThenBy(a => a.Label).ThenBy(a => a.Id)
            .Select(a => new CustomerAddressDto(a.Id, a.Label, a.AddressLine, a.Landmark, a.IsDefault))
            .ToListAsync(ct);

        return new CustomerDto(
            customer.Id, customer.Code, customer.Name, customer.Phone, customer.Phone2, customer.Email,
            customer.GroupId, customer.GroupName, customer.Birthday, customer.Notes, customer.IsBlocked,
            customer.LastOrderAt, addresses);
    }
}

// ----- Lookup by phone or name (used by the order screen later) -----

[RequirePermission(Permissions.CustomerView)]
public sealed record LookupCustomersQuery(string Term, int Max) : IRequest<IReadOnlyList<CustomerLookupDto>>;

internal sealed class LookupCustomersHandler(IApplicationDbContext db)
    : IRequestHandler<LookupCustomersQuery, IReadOnlyList<CustomerLookupDto>>
{
    private const int MaxResults = 20;

    public async Task<IReadOnlyList<CustomerLookupDto>> HandleAsync(LookupCustomersQuery request, CancellationToken ct)
    {
        var term = request.Term?.Trim() ?? string.Empty;
        var max = Math.Clamp(request.Max, 1, MaxResults);

        // Too short to be useful: return nothing instead of half the customer list.
        if (!CustomerRules.IsPhoneSearch(term, out _) && term.Length < CustomerRules.MinNameLength)
        {
            return [];
        }

        return await CustomerRules.ApplySearch(db.Set<Customer>().AsNoTracking(), term)
            .OrderBy(c => c.Name).ThenBy(c => c.Id)
            .Take(max)
            .Select(c => new CustomerLookupDto(
                c.Id,
                c.Code,
                c.Name,
                c.Phone,
                c.GroupId,
                c.Group != null ? c.Group.Name : null,
                c.Group != null ? c.Group.DiscountPercent : null,
                c.IsBlocked,
                db.Set<CustomerAddress>()
                    .Where(a => a.CustomerId == c.Id)
                    .OrderByDescending(a => a.IsDefault).ThenBy(a => a.Id)
                    .Select(a => a.AddressLine)
                    .FirstOrDefault()))
            .ToListAsync(ct);
    }
}

// ----- Save -----

[RequirePermission(Permissions.CustomerManage)]
public sealed record SaveCustomerCommand(
    Guid? Id,
    string Name,
    string Phone,
    string? Phone2,
    string? Email,
    Guid? GroupId,
    DateOnly? Birthday,
    string? Notes,
    bool IsBlocked,
    IReadOnlyList<SaveCustomerAddressRequest> Addresses) : IRequest<Guid>;

internal sealed class SaveCustomerValidator : AbstractValidator<SaveCustomerCommand>
{
    private const string PhoneMessage = "Enter a valid phone number, for example 0300 1234567.";

    public SaveCustomerValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Phone).NotEmpty().Must(p => PhoneNumber.TryNormalize(p, out _)).WithMessage(PhoneMessage);
        RuleFor(x => x.Phone2).Must(p => PhoneNumber.TryNormalize(p, out _)).When(x => !string.IsNullOrWhiteSpace(x.Phone2)).WithMessage(PhoneMessage);
        RuleFor(x => x.Email).EmailAddress().MaximumLength(256).When(x => !string.IsNullOrWhiteSpace(x.Email));
        RuleFor(x => x.Notes).MaximumLength(1000);
        RuleFor(x => x.Birthday)
            .Must(b => b is null || b.Value <= DateOnly.FromDateTime(DateTime.UtcNow))
            .WithMessage("The birthday cannot be in the future.");
        RuleFor(x => x.Addresses).NotNull().Must(a => a is null || a.Count <= CustomerRules.MaxAddresses)
            .WithMessage($"A customer can have at most {CustomerRules.MaxAddresses} addresses.");
        RuleForEach(x => x.Addresses).ChildRules(a =>
        {
            a.RuleFor(x => x.Label).NotEmpty().MaximumLength(50);
            a.RuleFor(x => x.AddressLine).NotEmpty().MaximumLength(500);
            a.RuleFor(x => x.Landmark).MaximumLength(200);
        });
    }
}

internal sealed class SaveCustomerHandler(IApplicationDbContext db, ICurrentUser current, AuditTrail audit)
    : IRequestHandler<SaveCustomerCommand, Guid>
{
    public async Task<Guid> HandleAsync(SaveCustomerCommand request, CancellationToken ct)
    {
        var tenantId = current.TenantId
            ?? throw new RequestRejectedException("no_tenant", "Customers belong to a business.");

        var isNew = request.Id is null;

        PhoneNumber.TryNormalize(request.Phone, out var phone);

        string? phone2 = null;

        if (!string.IsNullOrWhiteSpace(request.Phone2))
        {
            PhoneNumber.TryNormalize(request.Phone2, out var second);
            phone2 = second;
        }

        if (phone2 == phone)
        {
            throw new RequestRejectedException("phone_same", "The second phone number is the same as the first.");
        }

        // One phone number belongs to one customer, whether it is saved as the first or the second number.
        var taken = await db.Set<Customer>().AsNoTracking()
            .Where(c => c.Id != request.Id
                && (c.Phone == phone || c.Phone2 == phone
                    || (phone2 != null && (c.Phone == phone2 || c.Phone2 == phone2))))
            .Select(c => new { c.Name, c.Code })
            .FirstOrDefaultAsync(ct);

        if (taken is not null)
        {
            throw new RequestRejectedException("phone_exists", $"This phone number already belongs to {taken.Name} ({taken.Code}).");
        }

        if (request.GroupId is { } groupId && !await db.Set<CustomerGroup>().AnyAsync(g => g.Id == groupId, ct))
        {
            throw new RequestRejectedException("group_not_found", "The customer group does not exist.");
        }

        Customer customer;
        List<CustomerAddress> saved;
        object? before = null;

        if (isNew)
        {
            customer = new Customer
            {
                TenantId = tenantId,
                Code = CustomerCodes.Format(await CustomerCodes.NextNumberAsync(db, ct)),
            };

            db.Set<Customer>().Add(customer);
            saved = [];
        }
        else
        {
            customer = await db.Set<Customer>().FirstOrDefaultAsync(c => c.Id == request.Id, ct)
                ?? throw new RequestRejectedException("customer_not_found", "The customer does not exist.");

            saved = await db.Set<CustomerAddress>().Where(a => a.CustomerId == customer.Id).ToListAsync(ct);

            before = new { customer.Name, customer.Phone, customer.Phone2, customer.Email, customer.GroupId, customer.IsBlocked };
        }

        customer.Name = request.Name.Trim();
        customer.Phone = phone;
        customer.Phone2 = phone2;
        customer.Email = CustomerRules.Clean(request.Email);
        customer.GroupId = request.GroupId;
        customer.Birthday = request.Birthday;
        customer.Notes = CustomerRules.Clean(request.Notes);
        customer.IsBlocked = request.IsBlocked;

        SyncAddresses(db, tenantId, customer.Id, saved, request.Addresses);

        audit.Add(
            isNew ? "customers.customer.created" : "customers.customer.updated",
            "Customer",
            customer.Id,
            oldValues: before,
            newValues: new { customer.Code, customer.Name, customer.Phone, customer.Phone2, customer.Email, customer.GroupId, customer.IsBlocked });

        await db.SaveChangesAsync(ct);
        return customer.Id;
    }

    /// <summary>The request list replaces the saved addresses: update the known ones, add the new ones, remove the missing ones.</summary>
    private static void SyncAddresses(
        IApplicationDbContext db,
        Guid tenantId,
        Guid customerId,
        List<CustomerAddress> saved,
        IReadOnlyList<SaveCustomerAddressRequest> incoming)
    {
        var kept = new List<CustomerAddress>();

        foreach (var row in incoming)
        {
            CustomerAddress address;

            if (row.Id is { } id)
            {
                address = saved.FirstOrDefault(a => a.Id == id)
                    ?? throw new RequestRejectedException("address_not_found", "One of the addresses does not belong to this customer.");
            }
            else
            {
                address = new CustomerAddress { TenantId = tenantId, CustomerId = customerId };
                db.Set<CustomerAddress>().Add(address);
            }

            address.Label = row.Label.Trim();
            address.AddressLine = row.AddressLine.Trim();
            address.Landmark = CustomerRules.Clean(row.Landmark);
            kept.Add(address);
        }

        foreach (var gone in saved.Where(a => !kept.Contains(a)))
        {
            db.Set<CustomerAddress>().Remove(gone);
        }

        // At most one default: the first one that was marked, or the first address when none was.
        var defaultIndex = 0;

        for (var i = 0; i < incoming.Count; i++)
        {
            if (incoming[i].IsDefault)
            {
                defaultIndex = i;
                break;
            }
        }

        for (var i = 0; i < kept.Count; i++)
        {
            kept[i].IsDefault = i == defaultIndex;
        }
    }
}

// ----- Block, unblock and delete -----

[RequirePermission(Permissions.CustomerManage)]
public sealed record SetCustomerBlockedCommand(Guid Id, bool IsBlocked) : IRequest<bool>;

internal sealed class SetCustomerBlockedHandler(IApplicationDbContext db, AuditTrail audit) : IRequestHandler<SetCustomerBlockedCommand, bool>
{
    public async Task<bool> HandleAsync(SetCustomerBlockedCommand request, CancellationToken ct)
    {
        var customer = await db.Set<Customer>().FirstOrDefaultAsync(c => c.Id == request.Id, ct)
            ?? throw new RequestRejectedException("customer_not_found", "The customer does not exist.");

        if (customer.IsBlocked != request.IsBlocked)
        {
            customer.IsBlocked = request.IsBlocked;
            audit.Add(request.IsBlocked ? "customers.customer.blocked" : "customers.customer.unblocked", "Customer", customer.Id, newValues: new { customer.Name });
            await db.SaveChangesAsync(ct);
        }

        return true;
    }
}

[RequirePermission(Permissions.CustomerManage)]
public sealed record DeleteCustomerCommand(Guid Id) : IRequest<bool>;

internal sealed class DeleteCustomerHandler(IApplicationDbContext db, AuditTrail audit) : IRequestHandler<DeleteCustomerCommand, bool>
{
    public async Task<bool> HandleAsync(DeleteCustomerCommand request, CancellationToken ct)
    {
        var customer = await db.Set<Customer>().FirstOrDefaultAsync(c => c.Id == request.Id, ct)
            ?? throw new RequestRejectedException("customer_not_found", "The customer does not exist.");

        var inUse = customer.CurrentBalance != 0
            || customer.AdvanceBalance != 0
            || customer.LoyaltyPoints != 0
            || customer.LastOrderAt != null
            || await db.Set<Order>().AnyAsync(o => o.CustomerId == customer.Id, ct);

        if (inUse)
        {
            throw new RequestRejectedException("customer_in_use", "This customer has orders, a balance or points. Block the customer instead of deleting.");
        }

        var addresses = await db.Set<CustomerAddress>().Where(a => a.CustomerId == customer.Id).ToListAsync(ct);
        db.Set<CustomerAddress>().RemoveRange(addresses);
        db.Set<Customer>().Remove(customer);

        audit.Add("customers.customer.deleted", "Customer", customer.Id, oldValues: new { customer.Code, customer.Name, customer.Phone });

        await db.SaveChangesAsync(ct);
        return true;
    }
}

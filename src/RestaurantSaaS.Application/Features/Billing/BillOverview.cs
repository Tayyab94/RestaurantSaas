using FluentValidation;
using Microsoft.EntityFrameworkCore;
using RestaurantSaaS.Application.Abstractions;
using RestaurantSaaS.Application.Common.Exceptions;
using RestaurantSaaS.Application.Features.Orders;
using RestaurantSaaS.Application.Features.Settings;
using RestaurantSaaS.Application.Features.Tables;
using RestaurantSaaS.Application.Messaging;
using RestaurantSaaS.Application.Security;
using RestaurantSaaS.Contracts.Dtos;
using RestaurantSaaS.Contracts.Paging;
using RestaurantSaaS.Domain.Entities;
using RestaurantSaaS.Domain.Enums;
using RestaurantSaaS.Domain.Security;

namespace RestaurantSaaS.Application.Features.Billing;

// FR-M11-01: the bill of an order, the "waiting for payment" table colour and the invoice list.

[RequirePermission(Permissions.PaymentTake)]
public sealed record GetBillQuery(Guid OrderId) : IRequest<BillDto>;

internal sealed class GetBillHandler(IApplicationDbContext db) : IRequestHandler<GetBillQuery, BillDto>
{
    public Task<BillDto> HandleAsync(GetBillQuery request, CancellationToken ct) =>
        BillReader.ReadAsync(db, request.OrderId, ct);
}

/// <summary>
/// On: the bill is asked for, so the tables turn to Billing (purple). Off: the cashier left the bill screen without
/// paying; the tables go back to Occupied. Off does nothing once an invoice exists.
/// </summary>
[RequirePermission(Permissions.PaymentTake)]
public sealed record SetBillingCommand(Guid OrderId, bool On) : IRequest<bool>;

internal sealed class SetBillingHandler(IApplicationDbContext db, TableStatusService tableStatus)
    : IRequestHandler<SetBillingCommand, bool>
{
    public async Task<bool> HandleAsync(SetBillingCommand request, CancellationToken ct)
    {
        var order = await db.Set<Order>().FirstOrDefaultAsync(o => o.Id == request.OrderId, ct)
            ?? throw OrderRules.NotFound();

        BillingRules.RequireBillable(order);

        if (!request.On && await db.Set<Invoice>().AnyAsync(i => i.OrderId == order.Id && i.Status != InvoiceStatus.Void, ct))
        {
            return true;
        }

        var tableIds = await db.Set<OrderTable>().AsNoTracking()
            .Where(t => t.OrderId == order.Id)
            .Select(t => t.TableId)
            .ToListAsync(ct);

        foreach (var tableId in tableIds)
        {
            if (request.On)
            {
                await tableStatus.BillingAsync(tableId, order.Id, ct);
            }
            else
            {
                await tableStatus.OccupyAsync(tableId, order.Id, ct);
            }
        }

        await db.SaveChangesAsync(ct);
        return true;
    }
}

[RequirePermission(Permissions.InvoiceView)]
public sealed record GetInvoiceListQuery(Guid BranchId, DateOnly? Date, string? Search, int Page, int PageSize)
    : IRequest<PagedResult<InvoiceListItemDto>>;

internal sealed class GetInvoiceListValidator : AbstractValidator<GetInvoiceListQuery>
{
    public GetInvoiceListValidator()
    {
        RuleFor(x => x.Search).MaximumLength(50);
    }
}

internal sealed class GetInvoiceListHandler(IApplicationDbContext db)
    : IRequestHandler<GetInvoiceListQuery, PagedResult<InvoiceListItemDto>>
{
    // This list allows up to 300 rows, more than the general PageRequest limit.
    private const int DefaultPageSize = 50;
    private const int MaxPageSize = 300;

    public async Task<PagedResult<InvoiceListItemDto>> HandleAsync(GetInvoiceListQuery request, CancellationToken ct)
    {
        var query = db.Set<Invoice>().AsNoTracking()
            .Where(i => i.BranchId == request.BranchId && i.InvoiceType == InvoiceInvoiceType.Sale);

        if (request.Date is { } date)
        {
            query = query.Where(i => i.BusinessDate == date);
        }

        var search = request.Search?.Trim();

        if (!string.IsNullOrEmpty(search))
        {
            query = query.Where(i => i.InvoiceNumber.Contains(search) || (i.Order != null && i.Order.OrderNumber.Contains(search)));
        }

        var size = request.PageSize < 1 ? DefaultPageSize : Math.Min(request.PageSize, MaxPageSize);
        var total = await query.CountAsync(ct);

        // A page past the end (the list became shorter) shows the last page.
        var lastPage = Math.Max(1, (int)Math.Ceiling(total / (double)size));
        var page = Math.Clamp(request.Page, 1, lastPage);

        var items = await query
            .OrderByDescending(i => i.IssuedAt).ThenByDescending(i => i.InvoiceNumber)
            .Skip((page - 1) * size)
            .Take(size)
            .Select(i => new InvoiceListItemDto(
                i.Id, i.InvoiceNumber, i.OrderId, i.Order == null ? null : i.Order.OrderNumber, i.Status.ToString(), i.SplitLabel,
                i.TotalAmount, i.PaidAmount, i.CurrencyCode, i.IssuedAt, i.PrintCount))
            .ToListAsync(ct);

        return new PagedResult<InvoiceListItemDto>(items, page, size, total);
    }
}

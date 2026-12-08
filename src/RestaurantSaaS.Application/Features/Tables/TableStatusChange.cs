using Microsoft.EntityFrameworkCore;
using RestaurantSaaS.Application.Abstractions;
using RestaurantSaaS.Application.Common.Exceptions;
using RestaurantSaaS.Application.Features.Audit;
using RestaurantSaaS.Application.Messaging;
using RestaurantSaaS.Application.Security;
using RestaurantSaaS.Domain.Entities;
using RestaurantSaaS.Domain.Enums;
using RestaurantSaaS.Domain.Security;

namespace RestaurantSaaS.Application.Features.Tables;

/// <summary>
/// FR-M07-03: the one place that changes a table's status from an order. M09 (orders) and M11 (billing) call it.
/// It changes the rows but does not save; the caller saves it together with the order, so both succeed or both fail.
/// </summary>
internal sealed class TableStatusService(IApplicationDbContext db)
{
    /// <summary>An order is opened on the table: Occupied.</summary>
    public async Task OccupyAsync(Guid tableId, Guid orderId, CancellationToken ct)
    {
        var table = await GetAsync(tableId, ct);

        if (table.CurrentOrderId is { } current && current != orderId)
        {
            throw new RequestRejectedException("table_busy", "This table already has an open order.");
        }

        table.Status = TableStatus.Occupied;
        table.CurrentOrderId = orderId;
    }

    /// <summary>The bill is asked for: Billing.</summary>
    public async Task BillingAsync(Guid tableId, Guid orderId, CancellationToken ct)
    {
        var table = await GetAsync(tableId, ct);

        if (table.CurrentOrderId != orderId)
        {
            throw new RequestRejectedException("table_order_mismatch", "This order is not the open order of the table.");
        }

        table.Status = TableStatus.Billing;
    }

    /// <summary>The order is paid or cancelled: Free.</summary>
    public async Task ReleaseAsync(Guid tableId, Guid orderId, CancellationToken ct)
    {
        var table = await GetAsync(tableId, ct);

        if (table.CurrentOrderId is { } current && current != orderId)
        {
            throw new RequestRejectedException("table_order_mismatch", "This order is not the open order of the table.");
        }

        table.Status = TableStatus.Free;
        table.CurrentOrderId = null;
    }

    private async Task<RestaurantTable> GetAsync(Guid tableId, CancellationToken ct) =>
        await db.Set<RestaurantTable>().FirstOrDefaultAsync(t => t.Id == tableId, ct)
        ?? throw new RequestRejectedException("table_not_found", "The table does not exist.");
}

/// <summary>
/// By hand: Free or Reserved. As a test: Occupied or Billing too, so the colours can be checked before orders exist.
/// A table that has an open order cannot be changed by hand; the order decides.
/// </summary>
[RequirePermission(Permissions.TableManage)]
public sealed record SetTableStatusCommand(Guid Id, string Status, bool IsTest) : IRequest<bool>;

internal sealed class SetTableStatusHandler(IApplicationDbContext db, AuditTrail audit)
    : IRequestHandler<SetTableStatusCommand, bool>
{
    public async Task<bool> HandleAsync(SetTableStatusCommand request, CancellationToken ct)
    {
        if (!Enum.TryParse<TableStatus>(request.Status, ignoreCase: true, out var status) || !Enum.IsDefined(status))
        {
            throw new RequestRejectedException("status_invalid", "The status must be Free, Occupied, Reserved or Billing.");
        }

        if (!request.IsTest && status is not (TableStatus.Free or TableStatus.Reserved))
        {
            throw new RequestRejectedException("status_by_order", "Occupied and Billing are set by orders. Only Free and Reserved can be set by hand.");
        }

        var table = await db.Set<RestaurantTable>().FirstOrDefaultAsync(t => t.Id == request.Id, ct)
            ?? throw new RequestRejectedException("table_not_found", "The table does not exist.");

        if (table.CurrentOrderId is not null)
        {
            throw new RequestRejectedException("table_has_order", "This table has an open order. Its status follows the order.");
        }

        if (table.Status == status)
        {
            return true;
        }

        var old = table.Status;
        table.Status = status;

        audit.Add(
            request.IsTest ? "tables.status.test" : "tables.status.changed",
            "RestaurantTable",
            table.Id,
            oldValues: new { Status = old.ToString() },
            newValues: new { Status = status.ToString(), table.TableNumber },
            branchId: table.BranchId);

        await db.SaveChangesAsync(ct);
        return true;
    }
}

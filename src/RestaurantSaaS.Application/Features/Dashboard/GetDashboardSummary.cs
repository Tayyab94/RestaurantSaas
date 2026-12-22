using Microsoft.EntityFrameworkCore;
using RestaurantSaaS.Application.Abstractions;
using RestaurantSaaS.Application.Features.Billing;
using RestaurantSaaS.Application.Features.Orders;
using RestaurantSaaS.Application.Features.Reports;
using RestaurantSaaS.Application.Messaging;
using RestaurantSaaS.Application.Security;
using RestaurantSaaS.Contracts.Dtos;
using RestaurantSaaS.Domain.Entities;
using RestaurantSaaS.Domain.Enums;
using RestaurantSaaS.Domain.Security;

namespace RestaurantSaaS.Application.Features.Dashboard;

// FR-M12-03: live key figures from the real tables (all branches of the business).
//
// Rules (M12 assumptions):
// - "Today" is the business date of the business (its own time zone), the same date orders and invoices carry.
// - Sales are the same sales as in the reports (ReportScope.SoldInvoices), so the dashboard and the reports always agree.
// - The sales figures, chart and top items are only worked out when the user has Report.View. Other users (waiter, cashier)
//   get open orders, tables and recent orders only.
// - Pending deliveries, cash in drawer and low stock are not here: their modules are not built (screen shows N/A).

[RequirePermission(Permissions.DashboardView)]
public sealed record GetDashboardSummaryQuery : IRequest<DashboardSummaryDto>;

internal sealed class GetDashboardSummaryHandler(IApplicationDbContext db, ICurrentUser user, IClock clock)
    : IRequestHandler<GetDashboardSummaryQuery, DashboardSummaryDto>
{
    public async Task<DashboardSummaryDto> HandleAsync(GetDashboardSummaryQuery request, CancellationToken ct)
    {
        var tenantId = user.TenantId ?? Guid.Empty;
        var today = await OrderRules.BusinessDateAsync(db, tenantId, clock.UtcNow, ct);
        var places = await BillingRules.PlacesAsync(db, tenantId, ct);

        var currency = await db.Tenants.AsNoTracking()
            .Where(t => t.Id == tenantId)
            .Select(t => t.CurrencyCode)
            .FirstOrDefaultAsync(ct) ?? "PKR";

        var openOrders = await db.Set<Order>().AsNoTracking()
            .CountAsync(o => OrderRules.OpenStatuses.Contains(o.Status), ct);

        var tableCounts = await db.Set<RestaurantTable>().AsNoTracking()
            .Where(t => t.MergedIntoTableId == null)
            .GroupBy(t => t.Status)
            .Select(g => new { Status = g.Key, Count = g.Count() })
            .ToListAsync(ct);

        var tablesTotal = tableCounts.Sum(t => t.Count);
        var tablesOccupied = tableCounts.Where(t => t.Status is TableStatus.Occupied or TableStatus.Billing).Sum(t => t.Count);

        var recent = await ReadRecentOrdersAsync(today, ct);
        var showSales = user.HasPermission(Permissions.ReportView);

        if (!showSales)
        {
            return new DashboardSummaryDto(
                currency, places, today, false, 0m, 0m, openOrders, tablesOccupied, tablesTotal, [], [], [], recent);
        }

        var weekStart = today.AddDays(-6);

        var perDay = await ReportScope.SoldInvoices(db, null, weekStart, today)
            .GroupBy(i => i.BusinessDate)
            .Select(g => new { Date = g.Key, Amount = g.Sum(i => i.TotalAmount) })
            .ToListAsync(ct);

        var week = Enumerable.Range(0, 7)
            .Select(offset => weekStart.AddDays(offset))
            .Select(day => new SalesPointDto(day, perDay.Where(p => p.Date == day).Sum(p => p.Amount)))
            .ToList();

        var todaySales = week[6].Amount;
        var yesterdaySales = week[5].Amount;

        var typeCounts = await db.Set<Order>().AsNoTracking()
            .Where(o => o.BusinessDate >= weekStart && o.BusinessDate <= today && o.Status == OrderStatus.Completed)
            .GroupBy(o => o.OrderType)
            .Select(g => new { Type = g.Key, Count = g.Count() })
            .ToListAsync(ct);

        var shares = typeCounts
            .OrderByDescending(t => t.Count)
            .Select(t => new OrderTypeShareDto(TypeName(t.Type), t.Count))
            .ToList();

        var todayInvoices = ReportScope.SoldInvoices(db, null, today, today);

        var top = await db.Set<InvoiceItem>().AsNoTracking()
            .Where(ii => ii.OrderItemId != null && todayInvoices.Any(i => i.Id == ii.InvoiceId))
            .GroupBy(ii => new { ii.ItemName, ii.VariantName })
            .Select(g => new { g.Key.ItemName, g.Key.VariantName, Qty = g.Sum(x => x.Quantity), Amount = g.Sum(x => x.LineTotal) })
            .OrderByDescending(x => x.Qty).ThenByDescending(x => x.Amount)
            .Take(5)
            .ToListAsync(ct);

        var topItems = top
            .Select(x => new TopItemDto(
                string.IsNullOrWhiteSpace(x.VariantName) ? x.ItemName : $"{x.ItemName} ({x.VariantName})",
                (int)Math.Round(x.Qty, MidpointRounding.AwayFromZero),
                x.Amount))
            .ToList();

        return new DashboardSummaryDto(
            currency, places, today, true, todaySales, yesterdaySales, openOrders, tablesOccupied, tablesTotal, week, shares, topItems, recent);
    }

    private async Task<IReadOnlyList<RecentOrderDto>> ReadRecentOrdersAsync(DateOnly today, CancellationToken ct)
    {
        var rows = await db.Set<Order>().AsNoTracking()
            .Where(o => o.BusinessDate == today && o.Status != OrderStatus.Draft)
            .OrderByDescending(o => o.OpenedAt)
            .Take(6)
            .Select(o => new
            {
                o.OrderNumber,
                o.OrderType,
                TableNumber = o.Table == null ? null : o.Table.TableNumber,
                o.TokenNumber,
                o.CustomerName,
                o.CustomerPhone,
                o.TotalAmount,
                o.Status,
                o.OpenedAt,
            })
            .ToListAsync(ct);

        return rows
            .Select(o => new RecentOrderDto(
                o.OrderNumber,
                TypeName(o.OrderType),
                Reference(o.TableNumber, o.TokenNumber, o.CustomerName, o.CustomerPhone),
                o.TotalAmount,
                StatusName(o.Status),
                o.OpenedAt))
            .ToList();
    }

    private static string Reference(string? tableNumber, int? token, string? customerName, string? customerPhone)
    {
        if (!string.IsNullOrWhiteSpace(tableNumber))
        {
            return $"Table {tableNumber}";
        }

        if (token is { } number)
        {
            return $"Token {number}";
        }

        if (!string.IsNullOrWhiteSpace(customerName))
        {
            return customerName;
        }

        return string.IsNullOrWhiteSpace(customerPhone) ? "Walk-in" : customerPhone;
    }

    private static string TypeName(OrderOrderType type) => type switch
    {
        OrderOrderType.DineIn => "Dine-in",
        OrderOrderType.Takeaway => "Takeaway",
        _ => "Delivery",
    };

    private static string StatusName(OrderStatus status) => status switch
    {
        OrderStatus.InKitchen => "Preparing",
        OrderStatus.PendingApproval => "Pending approval",
        _ => status.ToString(),
    };
}

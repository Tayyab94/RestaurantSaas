using Microsoft.EntityFrameworkCore;
using RestaurantSaaS.Application.Abstractions;
using RestaurantSaaS.Application.Common.Exceptions;
using RestaurantSaaS.Application.Features.Notifications;
using RestaurantSaaS.Application.Features.Orders;
using RestaurantSaaS.Application.Messaging;
using RestaurantSaaS.Application.Security;
using RestaurantSaaS.Contracts.Dtos;
using RestaurantSaaS.Domain.Entities;
using RestaurantSaaS.Domain.Enums;
using RestaurantSaaS.Domain.Security;

namespace RestaurantSaaS.Application.Features.Kitchen;

[RequirePermission(Permissions.KitchenUpdate)]
public sealed record GetKitchenTicketsQuery(Guid BranchId) : IRequest<IReadOnlyList<KitchenTicketDto>>;

internal sealed class GetKitchenTicketsHandler(IApplicationDbContext db, IClock clock)
    : IRequestHandler<GetKitchenTicketsQuery, IReadOnlyList<KitchenTicketDto>>
{
    public async Task<IReadOnlyList<KitchenTicketDto>> HandleAsync(GetKitchenTicketsQuery request, CancellationToken ct)
    {
        var now = clock.UtcNow;

        // Older tickets are leftovers of an earlier day and would only clutter the screen.
        var since = now.AddHours(-24);

        var tickets = await db.Set<KitchenTicket>().AsNoTracking()
            .Where(t => t.BranchId == request.BranchId
                        && (t.Status == KitchenTicketStatus.New || t.Status == KitchenTicketStatus.Preparing)
                        && t.SentAt >= since
                        && t.Order.Status != OrderStatus.Cancelled)
            .OrderBy(t => t.SentAt)
            .Take(60)
            .Select(t => new
            {
                t.Id,
                t.TicketNumber,
                t.Order.OrderNumber,
                t.Order.OrderType,
                t.TableName,
                Waiter = t.Waiter.FullName,
                t.SentAt,
            })
            .ToListAsync(ct);

        var ids = tickets.Select(t => t.Id).ToList();

        var lines = await db.Set<KitchenTicketItem>().AsNoTracking()
            .Where(i => ids.Contains(i.KitchenTicketId) && !i.IsCancelled)
            .OrderBy(i => i.CreatedAt).ThenBy(i => i.Id)
            .ToListAsync(ct);

        return tickets
            .Select(t => new KitchenTicketDto(
                t.Id,
                t.TicketNumber,
                t.OrderNumber,
                t.OrderType.ToString(),
                t.TableName,
                t.Waiter,
                Math.Max(0, (int)(now - DateTime.SpecifyKind(t.SentAt, DateTimeKind.Utc)).TotalMinutes),
                lines.Where(l => l.KitchenTicketId == t.Id)
                    .Select(l => new KitchenTicketLineDto(l.Quantity, l.ItemName, l.VariantName, l.ModifiersText, l.Notes))
                    .ToList()))
            .Where(t => t.Lines.Count > 0)
            .ToList();
    }
}

/// <summary>
/// The whole ticket is ready (item by item comes with M14). The order becomes Ready when no other ticket of it
/// is still being cooked.
/// </summary>
[RequirePermission(Permissions.KitchenUpdate)]
public sealed record MarkTicketReadyCommand(Guid TicketId) : IRequest<bool>;

internal sealed class MarkTicketReadyHandler(
    IApplicationDbContext db,
    ICurrentUser current,
    IClock clock,
    NotificationPublisher notifications) : IRequestHandler<MarkTicketReadyCommand, bool>
{
    public async Task<bool> HandleAsync(MarkTicketReadyCommand request, CancellationToken ct)
    {
        var userId = current.UserId ?? throw new UnauthorizedException("unauthenticated", "Please sign in to continue.");
        var now = clock.UtcNow;

        var ticket = await db.Set<KitchenTicket>().FirstOrDefaultAsync(t => t.Id == request.TicketId, ct)
            ?? throw new RequestRejectedException("ticket_not_found", "The kitchen ticket does not exist.");

        // A second tap, or a second kitchen screen: nothing to do and no second alert.
        if (ticket.Status is KitchenTicketStatus.Ready or KitchenTicketStatus.Served)
        {
            return true;
        }

        var order = await db.Set<Order>().FirstOrDefaultAsync(o => o.Id == ticket.OrderId, ct)
            ?? throw OrderRules.NotFound();

        if (ticket.Status == KitchenTicketStatus.Cancelled || order.Status == OrderStatus.Cancelled)
        {
            throw new RequestRejectedException("ticket_cancelled", "This order was cancelled.");
        }

        var items = await db.Set<KitchenTicketItem>()
            .Where(i => i.KitchenTicketId == ticket.Id && !i.IsCancelled)
            .ToListAsync(ct);

        ticket.Status = KitchenTicketStatus.Ready;
        ticket.ReadyAt = now;

        foreach (var item in items)
        {
            item.Status = KitchenTicketItemStatus.Ready;
            item.ReadyAt = now;
        }

        var lines = await db.Set<OrderItem>()
            .Where(l => l.KitchenTicketId == ticket.Id
                        && (l.Status == OrderItemStatus.Sent || l.Status == OrderItemStatus.Preparing))
            .ToListAsync(ct);

        lines.ForEach(l => l.Status = OrderItemStatus.Ready);

        // A paid order can already be Completed; only an order that is still in the kitchen moves to Ready.
        if (order.Status == OrderStatus.InKitchen)
        {
            var stillCooking = await db.Set<KitchenTicket>().AnyAsync(
                t => t.OrderId == order.Id
                     && t.Id != ticket.Id
                     && (t.Status == KitchenTicketStatus.New || t.Status == KitchenTicketStatus.Preparing)
                     && db.Set<KitchenTicketItem>().Any(i => i.KitchenTicketId == t.Id && !i.IsCancelled),
                ct);

            if (!stillCooking)
            {
                order.Status = OrderStatus.Ready;
                OrderRules.AddHistory(db, order, OrderStatus.InKitchen.ToString(), OrderStatus.Ready, userId, now, $"Ticket {ticket.TicketNumber}");
            }
        }

        if (items.Count > 0)
        {
            var text = string.Join(", ", items.Select(i => $"{i.Quantity:0.###} x {i.ItemName}"));
            await notifications.OrderReadyAsync(order, ticket.TableName, text, userId, ct);
        }

        if (await OrderLoader.TrySaveAsync(db, ct) is not null)
        {
            throw OrderRules.Changed();
        }

        notifications.Flush();
        return true;
    }
}

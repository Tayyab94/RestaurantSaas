using Microsoft.EntityFrameworkCore;
using RestaurantSaaS.Application.Abstractions;
using RestaurantSaaS.Contracts.Dtos;
using RestaurantSaaS.Domain.Entities;
using RestaurantSaaS.Domain.Enums;
using RestaurantSaaS.Domain.Security;

namespace RestaurantSaaS.Application.Features.Notifications;

/// <summary>
/// Adds notifications to the current unit of work, so they are saved together with the change that caused them.
/// Call <see cref="Flush"/> after a successful save to push them to the screens.
/// </summary>
internal sealed class NotificationPublisher(IApplicationDbContext db, IClock clock, LiveBroker broker)
{
    /// <summary>Unread notifications older than this are deleted.</summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromDays(2);

    private const int MaxMessage = 1000;

    private readonly List<LiveMessage> _pending = [];

    /// <summary>To the kitchen users of the branch (everyone with Kitchen.Update), except the sender.</summary>
    public async Task NewOrderAsync(Order order, string? tableName, int itemCount, Guid actorId, CancellationToken ct)
    {
        var users = await BranchUsersAsync(order.BranchId, Permissions.KitchenUpdate, ct);
        users.Remove(actorId);

        Add(
            order,
            users,
            NotificationNotificationType.NewOrder,
            NotificationPriority.Normal,
            NotificationTargetType.BranchGroup,
            null,
            "New order",
            $"{Where(order, tableName)}, {order.OrderNumber}: {itemCount} new item(s)");
    }

    /// <summary>To the waiter who took the order and the cashiers of the branch, except the sender.</summary>
    public async Task OrderReadyAsync(Order order, string? tableName, string items, Guid actorId, CancellationToken ct)
    {
        var users = await BranchUsersAsync(order.BranchId, Permissions.PaymentTake, ct);

        if (await db.Users.AnyAsync(u => u.Id == order.WaiterId && u.IsActive, ct))
        {
            users.Add(order.WaiterId);
        }

        users.Remove(actorId);

        Add(
            order,
            users,
            NotificationNotificationType.OrderReady,
            NotificationPriority.High,
            NotificationTargetType.User,
            order.WaiterId,
            "Ready to serve",
            $"{Where(order, tableName)}, {order.OrderNumber}: {items}");
    }

    public void Flush()
    {
        foreach (var message in _pending)
        {
            broker.Publish(message);
        }

        _pending.Clear();
    }

    private static string Where(Order order, string? tableName) =>
        !string.IsNullOrWhiteSpace(tableName) ? $"Table {tableName}" : order.OrderType.ToString();

    private async Task<HashSet<Guid>> BranchUsersAsync(Guid branchId, string permission, CancellationToken ct)
    {
        var ids = await db.Set<UserBranch>().AsNoTracking()
            .Where(ub => ub.BranchId == branchId
                         && db.Users.Any(u => u.Id == ub.UserId && u.IsActive)
                         && db.UserRoles.Any(ur => ur.UserId == ub.UserId
                             && db.RolePermissions.Any(rp => rp.RoleId == ur.RoleId && rp.Permission.Key == permission)))
            .Select(ub => ub.UserId)
            .Distinct()
            .ToListAsync(ct);

        return ids.ToHashSet();
    }

    private void Add(
        Order order,
        IReadOnlyCollection<Guid> users,
        NotificationNotificationType type,
        NotificationPriority priority,
        NotificationTargetType target,
        Guid? targetUserId,
        string title,
        string message)
    {
        if (users.Count == 0)
        {
            return;
        }

        var now = clock.UtcNow;
        var notification = new Notification
        {
            TenantId = order.TenantId,
            BranchId = order.BranchId,
            NotificationType = type,
            Priority = priority,
            TargetType = target,
            TargetUserId = targetUserId,
            Title = title,
            Message = message.Length > MaxMessage ? message[..MaxMessage] : message,
            ReferenceType = "Order",
            ReferenceId = order.Id,
            ExpiresAt = now + Lifetime,
        };

        db.Set<Notification>().Add(notification);

        var dto = new NotificationDto(
            notification.Id, type.ToString(), title, notification.Message, priority == NotificationPriority.High, now, order.Id);

        foreach (var userId in users)
        {
            db.Set<NotificationRecipient>().Add(new NotificationRecipient
            {
                TenantId = order.TenantId,
                BranchId = order.BranchId,
                NotificationId = notification.Id,
                UserId = userId,
            });

            _pending.Add(new LiveMessage(order.TenantId, userId, dto));
        }
    }
}

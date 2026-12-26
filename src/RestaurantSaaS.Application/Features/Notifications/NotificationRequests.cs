using Microsoft.EntityFrameworkCore;
using RestaurantSaaS.Application.Abstractions;
using RestaurantSaaS.Application.Common.Exceptions;
using RestaurantSaaS.Application.Messaging;
using RestaurantSaaS.Contracts.Dtos;
using RestaurantSaaS.Domain.Entities;
using RestaurantSaaS.Domain.Enums;

namespace RestaurantSaaS.Application.Features.Notifications;

// Every user reads only their own notifications, so no permission is needed beyond being signed in.

public sealed record GetUnreadNotificationsQuery : IRequest<IReadOnlyList<NotificationDto>>;

internal sealed class GetUnreadNotificationsHandler(IApplicationDbContext db, ICurrentUser current, IClock clock)
    : IRequestHandler<GetUnreadNotificationsQuery, IReadOnlyList<NotificationDto>>
{
    private const int Take = 30;

    public async Task<IReadOnlyList<NotificationDto>> HandleAsync(GetUnreadNotificationsQuery request, CancellationToken ct)
    {
        var userId = current.UserId ?? throw new UnauthorizedException("unauthenticated", "Please sign in to continue.");
        var now = clock.UtcNow;

        var rows = await db.Set<NotificationRecipient>()
            .Include(r => r.Notification)
            .Where(r => r.UserId == userId && !r.IsRead && r.Notification.ExpiresAt > now)
            .OrderByDescending(r => r.CreatedAt)
            .Take(Take)
            .ToListAsync(ct);

        var fresh = rows.Where(r => r.DeliveredAt is null).ToList();

        if (fresh.Count > 0)
        {
            fresh.ForEach(r => r.DeliveredAt = now);
            await db.SaveChangesAsync(ct);
        }

        return rows
            .Select(r => new NotificationDto(
                r.Notification.Id,
                r.Notification.NotificationType.ToString(),
                r.Notification.Title,
                r.Notification.Message,
                r.Notification.Priority == NotificationPriority.High,
                DateTime.SpecifyKind(r.Notification.CreatedAt, DateTimeKind.Utc),
                r.Notification.ReferenceId))
            .ToList();
    }
}

/// <summary>NotificationId null marks everything as read.</summary>
public sealed record MarkNotificationsReadCommand(Guid? NotificationId) : IRequest<bool>;

internal sealed class MarkNotificationsReadHandler(IApplicationDbContext db, ICurrentUser current, IClock clock)
    : IRequestHandler<MarkNotificationsReadCommand, bool>
{
    public async Task<bool> HandleAsync(MarkNotificationsReadCommand request, CancellationToken ct)
    {
        var userId = current.UserId ?? throw new UnauthorizedException("unauthenticated", "Please sign in to continue.");

        var query = db.Set<NotificationRecipient>().Where(r => r.UserId == userId && !r.IsRead);

        if (request.NotificationId is { } id)
        {
            query = query.Where(r => r.NotificationId == id);
        }

        var rows = await query.ToListAsync(ct);
        var now = clock.UtcNow;

        foreach (var row in rows)
        {
            row.IsRead = true;
            row.ReadAt = now;
        }

        await db.SaveChangesAsync(ct);
        return true;
    }
}

using Microsoft.EntityFrameworkCore;
using RestaurantSaaS.Domain.Entities;

namespace RestaurantSaaS.Infrastructure.Persistence;

/// <summary>Removes old notifications of every business for good (the database keeps only what is needed).</summary>
public static class NotificationCleanup
{
    public static readonly TimeSpan KeepFor = TimeSpan.FromDays(2);

    public static async Task DeleteOldAsync(AppDbContext db, DateTime utcNow, CancellationToken ct = default)
    {
        var cutoff = utcNow - KeepFor;

        // Recipients first: they point to the notification.
        await db.Set<NotificationRecipient>().IgnoreQueryFilters().Where(r => r.CreatedAt < cutoff).ExecuteDeleteAsync(ct);
        await db.Set<Notification>().IgnoreQueryFilters().Where(n => n.CreatedAt < cutoff).ExecuteDeleteAsync(ct);
    }
}

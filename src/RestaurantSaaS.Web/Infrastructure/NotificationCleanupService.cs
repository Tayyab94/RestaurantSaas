using RestaurantSaaS.Application.Abstractions;
using RestaurantSaaS.Infrastructure.Persistence;

namespace RestaurantSaaS.Web.Infrastructure;

/// <summary>A server runs for weeks, so old notifications are removed every few hours, not only at start-up.</summary>
internal sealed class NotificationCleanupService(IServiceScopeFactory scopes, ILogger<NotificationCleanupService> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromHours(6));

        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                var clock = scope.ServiceProvider.GetRequiredService<IClock>();
                await NotificationCleanup.DeleteOldAsync(db, clock.UtcNow, stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Old notifications could not be removed.");
            }
        }
    }
}

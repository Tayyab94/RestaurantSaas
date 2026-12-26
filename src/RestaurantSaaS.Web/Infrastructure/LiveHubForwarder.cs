using Microsoft.AspNetCore.SignalR;
using RestaurantSaaS.Application.Features.Notifications;
using RestaurantSaaS.Web.Hubs;

namespace RestaurantSaaS.Web.Infrastructure;

/// <summary>Sends every live message of the application to the SignalR clients (connected desktop, later mobile).</summary>
internal sealed class LiveHubForwarder(
    LiveBroker broker,
    IHubContext<PosHub, IPosHubClient> hub,
    ILogger<LiveHubForwarder> logger) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken)
    {
        broker.Published += OnPublished;
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        broker.Published -= OnPublished;
        return Task.CompletedTask;
    }

    private void OnPublished(LiveMessage message) => _ = SendAsync(message);

    private async Task SendAsync(LiveMessage message)
    {
        try
        {
            await hub.Clients.Group(HubGroups.User(message.TenantId, message.UserId)).NotificationReceived(message.Notification);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "A live notification could not be sent. It stays in the unread list.");
        }
    }
}

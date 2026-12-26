using RestaurantSaaS.Contracts.Dtos;

namespace RestaurantSaaS.Application.Features.Notifications;

public sealed record LiveMessage(Guid TenantId, Guid UserId, NotificationDto Notification);

/// <summary>
/// In-process distribution of live messages (one server instance). Screens of the web app and the SignalR
/// forwarder subscribe. A multi-server cloud deployment needs a backplane later.
/// </summary>
public sealed class LiveBroker
{
    public event Action<LiveMessage>? Published;

    public void Publish(LiveMessage message)
    {
        var handlers = Published;

        if (handlers is null)
        {
            return;
        }

        foreach (var handler in handlers.GetInvocationList().Cast<Action<LiveMessage>>())
        {
            try
            {
                handler(message);
            }
            catch (Exception)
            {
                // One broken screen must not stop the others, or fail the order that was just saved.
                // The notification is in the database, so that user still sees it in the unread list.
            }
        }
    }
}

using RestaurantSaaS.Application.Features.Notifications;
using RestaurantSaaS.Contracts.Dtos;
using RestaurantSaaS.Contracts.Services;

namespace RestaurantSaaS.Application.Services;

/// <summary>Live messages for screens that run in the server process (web and standalone desktop).</summary>
internal sealed class LocalLiveConnection(LiveBroker broker) : ILiveConnection, IDisposable
{
    private Guid _tenantId;
    private Guid _userId;
    private bool _subscribed;

    public LiveState State => LiveState.Online;

    public event Action<NotificationDto>? Received;

    // The state never changes in-process; Blazor itself shows a lost browser connection.
    public event Action? StateChanged
    {
        add { }
        remove { }
    }

    public Task StartAsync(Guid tenantId, Guid userId)
    {
        _tenantId = tenantId;
        _userId = userId;

        if (!_subscribed)
        {
            broker.Published += OnPublished;
            _subscribed = true;
        }

        return Task.CompletedTask;
    }

    public Task StopAsync()
    {
        Dispose();
        return Task.CompletedTask;
    }

    public void Dispose()
    {
        broker.Published -= OnPublished;
        _subscribed = false;
    }

    private void OnPublished(LiveMessage message)
    {
        if (message.TenantId == _tenantId && message.UserId == _userId)
        {
            Received?.Invoke(message.Notification);
        }
    }
}

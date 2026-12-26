using RestaurantSaaS.Contracts.Dtos;

namespace RestaurantSaaS.Contracts.Services;

public enum LiveState
{
    Connecting,
    Online,
    Reconnecting,
    Offline,
}

/// <summary>
/// Live messages to this screen. In the web app the server raises them in-process; the connected desktop app
/// receives them over SignalR. Events can come from any thread.
/// </summary>
public interface ILiveConnection
{
    LiveState State { get; }

    event Action<NotificationDto>? Received;

    /// <summary>Raised when State changes. After a change to Online the screen reads the unread list again.</summary>
    event Action? StateChanged;

    Task StartAsync(Guid tenantId, Guid userId);

    Task StopAsync();
}

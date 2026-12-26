//using Microsoft.AspNetCore.SignalR.Client;
//using RestaurantSaaS.Contracts.Dtos;
//using RestaurantSaaS.Contracts.Services;
//using RestaurantSaaS.Shared.UI.Services.Auth;

//namespace RestaurantSaaS.Shared.UI.Services.Remote;

//internal sealed record RemoteLiveOptions(Uri ServerBaseAddress);

///// <summary>
///// SignalR connection of the connected desktop app. It keeps trying until it is stopped. Missed messages are not
///// replayed by the hub: after a reconnect the screen reads the unread list again.
///// </summary>
//internal sealed class RemoteLiveConnection(RemoteLiveOptions options, AuthSession session) : ILiveConnection, IAsyncDisposable
//{
//    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(5);

//    private HubConnection? _hub;
//    private CancellationTokenSource? _stop;
//    private Guid _userId;

//    public LiveState State { get; private set; } = LiveState.Offline;

//    public event Action<NotificationDto>? Received;

//    public event Action? StateChanged;

//    public async Task StartAsync(Guid tenantId, Guid userId)
//    {
//        // The server takes the user from the token; the ids only tell us when another user signed in.
//        if (_hub is not null && _userId == userId)
//        {
//            return;
//        }

//        await StopAsync();

//        _userId = userId;
//        _stop = new CancellationTokenSource();

//        var hub = new HubConnectionBuilder()
//            .WithUrl(
//                new Uri(options.ServerBaseAddress, "hubs/pos"),
//                o => o.AccessTokenProvider = async () => await session.GetAccessTokenAsync())
//            .WithAutomaticReconnect(new KeepTrying())
//            .Build();

//        hub.On<NotificationDto>("NotificationReceived", n => Received?.Invoke(n));

//        hub.Reconnecting += _ => SetStateAsync(LiveState.Reconnecting);
//        hub.Reconnected += _ => SetStateAsync(LiveState.Online);

//        var token = _stop.Token;

//        // Closed by the server (restart, license): connect again.
//        hub.Closed += async _ =>
//        {
//            if (!token.IsCancellationRequested)
//            {
//                await SetStateAsync(LiveState.Offline);
//                _ = ConnectAsync(hub, token);
//            }
//        };

//        _hub = hub;
//        _ = ConnectAsync(hub, token);
//    }

//    public async Task StopAsync()
//    {
//        var hub = _hub;
//        _hub = null;

//        if (_stop is not null)
//        {
//            await _stop.CancelAsync();
//            _stop = null;
//        }

//        if (hub is not null)
//        {
//            await hub.DisposeAsync();
//        }

//        State = LiveState.Offline;
//    }

//    public async ValueTask DisposeAsync() => await StopAsync();

//    private async Task ConnectAsync(HubConnection hub, CancellationToken ct)
//    {
//        await SetStateAsync(LiveState.Connecting);

//        while (!ct.IsCancellationRequested)
//        {
//            try
//            {
//                await hub.StartAsync(ct);
//                await SetStateAsync(LiveState.Online);
//                return;
//            }
//            catch (Exception) when (!ct.IsCancellationRequested)
//            {
//                await SetStateAsync(LiveState.Offline);
//            }
//            catch (Exception)
//            {
//                return;
//            }

//            try
//            {
//                await Task.Delay(RetryDelay, ct);
//            }
//            catch (OperationCanceledException)
//            {
//                return;
//            }
//        }
//    }

//    private Task SetStateAsync(LiveState state)
//    {
//        State = state;
//        StateChanged?.Invoke();
//        return Task.CompletedTask;
//    }

//    private sealed class KeepTrying : IRetryPolicy
//    {
//        public TimeSpan? NextRetryDelay(RetryContext retryContext) =>
//            TimeSpan.FromSeconds(Math.Min(10, 1 + retryContext.PreviousRetryCount * 2));
//    }
//}


using Microsoft.AspNetCore.SignalR.Client;
using RestaurantSaaS.Contracts.Dtos;
using RestaurantSaaS.Contracts.Services;
using RestaurantSaaS.Shared.UI.Services.Auth;

namespace RestaurantSaaS.Shared.UI.Services.Remote;

internal sealed record RemoteLiveOptions(Uri ServerBaseAddress);

/// <summary>
/// SignalR connection of the connected desktop app. It keeps trying until it is stopped. Missed messages are not
/// replayed by the hub: after a reconnect the screen reads the unread list again.
/// </summary>
internal sealed class RemoteLiveConnection(RemoteLiveOptions options, AuthSession session) : ILiveConnection, IAsyncDisposable
{
    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(5);

    private HubConnection? _hub;
    private CancellationTokenSource? _stop;
    private Guid _userId;

    public LiveState State { get; private set; } = LiveState.Offline;

    public event Action<NotificationDto>? Received;

    public event Action? StateChanged;

    public async Task StartAsync(Guid tenantId, Guid userId)
    {
        // The server takes the user from the token; the ids only tell us when another user signed in.
        if (_hub is not null && _userId == userId)
        {
            return;
        }

        await StopAsync();

        _userId = userId;
        _stop = new CancellationTokenSource();

        var hub = new HubConnectionBuilder()
            .WithUrl(
                new Uri(options.ServerBaseAddress, "hubs/pos"),
                o => o.AccessTokenProvider = async () => await session.GetAccessTokenAsync())
            .WithAutomaticReconnect(new KeepTrying())
            .Build();

        hub.On<NotificationDto>("NotificationReceived", n => Received?.Invoke(n));

        hub.Reconnecting += _ => SetStateAsync(LiveState.Reconnecting);
        hub.Reconnected += _ => SetStateAsync(LiveState.Online);

        var token = _stop.Token;

        // Closed by the server (restart, license): connect again.
        hub.Closed += async error =>
        {
            if (!token.IsCancellationRequested)
            {
                await SetStateAsync(LiveState.Offline);
                _ = ConnectAsync(hub, token);
            }
        };

        _hub = hub;
        _ = ConnectAsync(hub, token);
    }

    public async Task StopAsync()
    {
        var hub = _hub;
        _hub = null;

        if (_stop is not null)
        {
            await _stop.CancelAsync();
            _stop = null;
        }

        if (hub is not null)
        {
            await hub.DisposeAsync();
        }

        State = LiveState.Offline;
    }

    public async ValueTask DisposeAsync() => await StopAsync();

    private async Task ConnectAsync(HubConnection hub, CancellationToken ct)
    {
        await SetStateAsync(LiveState.Connecting);

        while (!ct.IsCancellationRequested)
        {
            try
            {
                await hub.StartAsync(ct);
                await SetStateAsync(LiveState.Online);
                return;
            }
            catch (Exception) when (!ct.IsCancellationRequested)
            {
                await SetStateAsync(LiveState.Offline);
            }
            catch (Exception)
            {
                return;
            }

            try
            {
                await Task.Delay(RetryDelay, ct);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    private Task SetStateAsync(LiveState state)
    {
        State = state;
        StateChanged?.Invoke();
        return Task.CompletedTask;
    }

    private sealed class KeepTrying : IRetryPolicy
    {
        public TimeSpan? NextRetryDelay(RetryContext retryContext) =>
            TimeSpan.FromSeconds(Math.Min(10, 1 + retryContext.PreviousRetryCount * 2));
    }
}


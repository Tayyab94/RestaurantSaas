using RestaurantSaaS.Contracts.Dtos;
using RestaurantSaaS.Contracts.Services;

namespace RestaurantSaaS.Shared.UI.Services.Remote;

internal sealed class RemoteNotificationService(RemoteApiClient api) : INotificationService
{
    public async Task<IReadOnlyList<NotificationDto>> GetUnreadAsync(CancellationToken ct = default) =>
        await api.GetAsync<List<NotificationDto>>("api/v1/notifications/unread", ct);

    public Task MarkReadAsync(Guid notificationId, CancellationToken ct = default) =>
        api.PostAsync($"api/v1/notifications/{notificationId}/read", null, authenticated: true, ct);

    public Task MarkAllReadAsync(CancellationToken ct = default) =>
        api.PostAsync("api/v1/notifications/read-all", null, authenticated: true, ct);
}

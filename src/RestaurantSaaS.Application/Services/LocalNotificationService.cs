using RestaurantSaaS.Application.Features.Notifications;
using RestaurantSaaS.Contracts.Dtos;
using RestaurantSaaS.Contracts.Services;

namespace RestaurantSaaS.Application.Services;

internal sealed class LocalNotificationService(LocalExecutor executor) : INotificationService
{
    public Task<IReadOnlyList<NotificationDto>> GetUnreadAsync(CancellationToken ct = default) =>
        executor.SendAsync(new GetUnreadNotificationsQuery(), ct);

    public async Task MarkReadAsync(Guid notificationId, CancellationToken ct = default) =>
        await executor.SendAsync(new MarkNotificationsReadCommand(notificationId), ct);

    public async Task MarkAllReadAsync(CancellationToken ct = default) =>
        await executor.SendAsync(new MarkNotificationsReadCommand(null), ct);
}

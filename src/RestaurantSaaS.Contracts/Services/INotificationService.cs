using RestaurantSaaS.Contracts.Dtos;

namespace RestaurantSaaS.Contracts.Services;

/// <summary>The notifications of the signed-in user (M13).</summary>
public interface INotificationService
{
    Task<IReadOnlyList<NotificationDto>> GetUnreadAsync(CancellationToken ct = default);

    Task MarkReadAsync(Guid notificationId, CancellationToken ct = default);

    Task MarkAllReadAsync(CancellationToken ct = default);
}

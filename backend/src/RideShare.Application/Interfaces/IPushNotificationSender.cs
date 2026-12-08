namespace RideShare.Application.Interfaces;

public sealed record PushNotificationMessage(
    Guid UserId,
    string Platform,
    string PushToken,
    string Title,
    string Body,
    string? LinkUrl = null,
    Guid? RelatedTransportId = null,
    string? NotificationType = null);

public interface IPushNotificationSender
{
    Task SendAsync(PushNotificationMessage message, CancellationToken cancellationToken = default);
}
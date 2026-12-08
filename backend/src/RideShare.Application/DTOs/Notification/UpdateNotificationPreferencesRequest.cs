namespace RideShare.Application.DTOs.Notification;

public class UpdateNotificationPreferencesRequest
{
    public IReadOnlyList<NotificationPreferenceItemRequest> Preferences { get; set; } =
        Array.Empty<NotificationPreferenceItemRequest>();
}
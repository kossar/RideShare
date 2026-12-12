namespace RideShare.Application.DTOs.Notification;

public class UpdateNotificationPreferencesRequest
{
    public IReadOnlyList<NotificationPreferenceItemRequest> Preferences { get; set; } =
        Array.Empty<NotificationPreferenceItemRequest>();

    public IReadOnlyList<int>? DepartureReminderMinutes { get; set; }
}
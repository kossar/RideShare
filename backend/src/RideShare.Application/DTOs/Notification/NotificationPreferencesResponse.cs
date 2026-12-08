namespace RideShare.Application.DTOs.Notification;

public class NotificationPreferencesResponse
{
    public IReadOnlyList<NotificationPreferenceModel> Preferences { get; set; } =
        Array.Empty<NotificationPreferenceModel>();
}
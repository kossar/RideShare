using RideShare.Application.Common;

namespace RideShare.Application.DTOs.Notification;

public class NotificationPreferencesResponse
{
    public IReadOnlyList<NotificationPreferenceModel> Preferences { get; set; } =
        Array.Empty<NotificationPreferenceModel>();

    public IReadOnlyList<int> DepartureReminderMinutes { get; set; } =
        DepartureReminderSchedule.DefaultLeadMinutes;
}
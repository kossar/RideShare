namespace RideShare.Infrastructure.Services;

/// <summary>
/// Configuration options for <see cref="DepartureReminderBackgroundService"/>.
/// </summary>
public class DepartureReminderOptions
{
    public const string SectionName = "DepartureReminder";

    public TimeSpan PollingInterval { get; set; } = TimeSpan.FromMinutes(5);
    public int BatchSize { get; set; } = 100;
}
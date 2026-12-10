namespace RideShare.Infrastructure.Services;

/// <summary>
/// Configuration options for <see cref="RideCompletionBackgroundService"/>.
/// </summary>
public class RideCompletionOptions
{
    public const string SectionName = "RideCompletion";

    public TimeSpan GracePeriod { get; set; } = TimeSpan.FromHours(6);
    public TimeSpan NoShowReportingWindow { get; set; } = TimeSpan.FromHours(24);
    public TimeSpan PollingInterval { get; set; } = TimeSpan.FromMinutes(15);
    public int BatchSize { get; set; } = 100;
}
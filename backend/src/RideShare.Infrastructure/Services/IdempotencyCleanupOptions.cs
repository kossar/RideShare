namespace RideShare.Infrastructure.Services;

/// <summary>
/// Configuration options for <see cref="IdempotencyCleanupBackgroundService"/>.
/// </summary>
public class IdempotencyCleanupOptions
{
    public const string SectionName = "IdempotencyCleanup";

    public TimeSpan PollingInterval { get; set; } = TimeSpan.FromHours(1);
    public int BatchSize { get; set; } = 500;
}
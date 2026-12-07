namespace RideShare.Application.Services;

/// <summary>
/// Transitions overdue accepted rides to completed and sends post-ride review reminders.
/// </summary>
public interface IRideCompletionService
{
    Task<int> CompleteDueRidesAsync(
        TimeSpan gracePeriod,
        int batchSize = 100,
        DateTime? utcNow = null,
        CancellationToken cancellationToken = default);
}
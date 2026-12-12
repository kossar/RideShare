namespace RideShare.Application.Services;

public interface IDepartureReminderService
{
    Task<int> SendDueRemindersAsync(
        int batchSize = 100,
        DateTime? utcNow = null,
        CancellationToken cancellationToken = default);
}
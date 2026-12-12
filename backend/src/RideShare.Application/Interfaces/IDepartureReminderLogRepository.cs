using RideShare.Domain.Entities;

namespace RideShare.Application.Interfaces;

public interface IDepartureReminderLogRepository
{
    Task<HashSet<(Guid TransportId, Guid UserId, int LeadMinutes, DateTime ScheduledDepartureAtUtc)>> GetSentKeysAsync(
        IReadOnlyCollection<Guid> transportIds,
        CancellationToken cancellationToken = default);

    Task<bool> TryRecordSentAsync(
        DepartureReminderLog log,
        CancellationToken cancellationToken = default);

    Task DeleteByIdAsync(
        Guid logId,
        CancellationToken cancellationToken = default);
}
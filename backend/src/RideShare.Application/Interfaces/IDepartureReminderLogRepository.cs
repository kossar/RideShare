using RideShare.Domain.Entities;

namespace RideShare.Application.Interfaces;

public interface IDepartureReminderLogRepository
{
    Task<HashSet<(Guid TransportId, Guid UserId, int LeadMinutes, DateTime ScheduledDepartureAtUtc)>> GetSentKeysAsync(
        IReadOnlyCollection<Guid> transportIds,
        CancellationToken cancellationToken = default);

    Task<HashSet<(Guid TargetAdId, bool IsNeedAd, Guid UserId, DateTime ScheduledDepartureAtUtc)>> GetSentTriageListingKeysAsync(
        IReadOnlyCollection<Guid> needIds,
        IReadOnlyCollection<Guid> offerIds,
        int triageLeadMinutes,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(new HashSet<(Guid TargetAdId, bool IsNeedAd, Guid UserId, DateTime ScheduledDepartureAtUtc)>());

    Task<bool> TryRecordSentAsync(
        DepartureReminderLog log,
        CancellationToken cancellationToken = default);

    Task DeleteByIdAsync(
        Guid logId,
        CancellationToken cancellationToken = default);
}
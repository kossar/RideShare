using RideShare.Application.Helpers;
using RideShare.Domain.Entities;

namespace RideShare.Application.Interfaces;

public sealed record WaitlistNotificationRecipient(
    Guid UserId,
    string? Email,
    string FullName,
    string? PreferredLocale,
    int RequestedSeats,
    int RemainingSeats);

public interface IOfferWaitlistRepository
{
    Task<OfferWaitlistEntry?> GetActiveEntryForUpdateAsync(
        Guid transportOfferId,
        Guid userId,
        CancellationToken cancellationToken = default);

    Task<bool> HasActiveEntryAsync(
        Guid transportOfferId,
        Guid userId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<WaitlistNotificationRecipient>> ClaimEligibleEntriesForNotificationAsync(
        Guid transportOfferId,
        Guid offerOwnerUserId,
        IReadOnlyList<RouteStopInfo> orderedStops,
        int[] legRemainingSeats,
        DateTime utcNow,
        CancellationToken cancellationToken = default);

    Task<int> SoftDeleteByOfferIdsAsync(
        IReadOnlyCollection<Guid> offerIds,
        DateTime deletedAtUtc,
        CancellationToken cancellationToken = default);

    Task<int> SoftDeleteByUserIdAsync(
        Guid userId,
        DateTime deletedAtUtc,
        CancellationToken cancellationToken = default);

    Task<int> SoftDeleteBetweenUsersAsync(
        Guid userAId,
        Guid userBId,
        DateTime deletedAtUtc,
        CancellationToken cancellationToken = default);

    OfferWaitlistEntry Add(OfferWaitlistEntry entry);
    void Remove(OfferWaitlistEntry entry);
}

public sealed class NullOfferWaitlistRepository : IOfferWaitlistRepository
{
    public static readonly NullOfferWaitlistRepository Instance = new();

    private NullOfferWaitlistRepository()
    {
    }

    public Task<OfferWaitlistEntry?> GetActiveEntryForUpdateAsync(
        Guid transportOfferId,
        Guid userId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult<OfferWaitlistEntry?>(null);

    public Task<bool> HasActiveEntryAsync(
        Guid transportOfferId,
        Guid userId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(false);

    public Task<IReadOnlyList<WaitlistNotificationRecipient>> ClaimEligibleEntriesForNotificationAsync(
        Guid transportOfferId,
        Guid offerOwnerUserId,
        IReadOnlyList<RouteStopInfo> orderedStops,
        int[] legRemainingSeats,
        DateTime utcNow,
        CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<WaitlistNotificationRecipient>>([]);

    public Task<int> SoftDeleteByOfferIdsAsync(
        IReadOnlyCollection<Guid> offerIds,
        DateTime deletedAtUtc,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(0);

    public Task<int> SoftDeleteByUserIdAsync(
        Guid userId,
        DateTime deletedAtUtc,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(0);

    public Task<int> SoftDeleteBetweenUsersAsync(
        Guid userAId,
        Guid userBId,
        DateTime deletedAtUtc,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(0);

    public OfferWaitlistEntry Add(OfferWaitlistEntry entry) => entry;

    public void Remove(OfferWaitlistEntry entry)
    {
    }
}
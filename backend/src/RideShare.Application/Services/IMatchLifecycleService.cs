using RideShare.Application.DTOs.Transport;
using RideShare.Application.Interfaces;

namespace RideShare.Application.Services;

public sealed record MatchCascadeResult(
    IReadOnlyList<NotificationRecipientPayload> Notifications,
    IReadOnlyList<(Guid PassengerUserId, Guid DriverUserId, MatchStatusChangedEvent Event)> RealtimeEvents)
{
    public static readonly MatchCascadeResult Empty = new([], []);
}

public interface IMatchLifecycleService
{
    Task<MatchCascadeResult> CancelMatchesForDeletedAdAsync(
        IReadOnlyCollection<ActiveMatchCascadeInfo> activeMatches,
        Guid ownerUserId,
        string cancellationReason,
        string notificationBodyReason,
        CancellationToken cancellationToken = default);

    Task<MatchCascadeResult> CancelMatchesForDeletedAdAsync(
        IReadOnlyCollection<ActiveMatchCascadeInfo> activeMatches,
        Guid ownerUserId,
        string cancellationReason,
        string notificationBodyReason,
        DateTime? cancelledAtUtc,
        string? customCancellationReason = null,
        bool attributeToOwner = true,
        CancellationToken cancellationToken = default) =>
        CancelMatchesForDeletedAdAsync(
            activeMatches,
            ownerUserId,
            cancellationReason,
            notificationBodyReason,
            cancellationToken);

    Task<MatchCascadeResult> CancelActiveMatchesAndFutureAdsForUserAsync(
        Guid userId,
        DateTime utcNow,
        string cancellationReason,
        string notificationBodyReason,
        CancellationToken cancellationToken = default);

    Task DispatchCancellationNotificationsAsync(
        MatchCascadeResult cascade,
        CancellationToken cancellationToken = default);

    Task NotifyMaterialRideUpdateAsync(
        IReadOnlyCollection<ActiveMatchCascadeInfo> activeMatches,
        Guid ownerUserId,
        string linkUrl,
        string routeLabel,
        string changedFieldsSummary,
        CancellationToken cancellationToken = default);
}
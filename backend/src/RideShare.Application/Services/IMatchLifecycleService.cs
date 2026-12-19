using RideShare.Application.Common;
using RideShare.Application.DTOs.Transport;
using RideShare.Application.Helpers;
using RideShare.Application.Interfaces;

namespace RideShare.Application.Services;

public sealed record MatchCooldownNotification(
    Guid RecipientUserId,
    NotificationTemplate Template,
    string LinkUrl = "/profile",
    Guid? RelatedTransportId = null);

public sealed record MatchCascadeResult(
    IReadOnlyList<NotificationRecipientPayload> Notifications,
    IReadOnlyList<(Guid PassengerUserId, Guid DriverUserId, MatchStatusChangedEvent Event)> RealtimeEvents,
    MatchCooldownNotification? CooldownNotification = null,
    IReadOnlyList<WaitlistDispatchBatch>? WaitlistBatches = null)
{
    public static readonly MatchCascadeResult Empty = new([], [], null, []);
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
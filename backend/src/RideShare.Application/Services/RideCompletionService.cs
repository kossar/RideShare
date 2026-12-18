using System.Globalization;
using Microsoft.Extensions.Logging;
using RideShare.Application.Common;
using RideShare.Application.DTOs.Transport;
using RideShare.Application.Interfaces;
using RideShare.Domain.Enums;

namespace RideShare.Application.Services;

/// <summary>
/// Completes past accepted rides after a configurable grace period and notifies both participants to review.
/// </summary>
public class RideCompletionService : IRideCompletionService
{
    private const int DefaultBatchSize = 100;
    private const int MaxBatchSize = 500;
    private const int MaxBatchesPerSweep = 100;

    private readonly IUnitOfWork _unitOfWork;
    private readonly INotificationService _notificationService;
    private readonly IPostCommitDispatcher _postCommitDispatcher;
    private readonly ILogger<RideCompletionService> _logger;
    private readonly TimeProvider _timeProvider;
    private readonly TimeSpan _decisionCutoff;

    public RideCompletionService(
        IUnitOfWork unitOfWork,
        INotificationService notificationService,
        ILogger<RideCompletionService> logger,
        IRealtimeNotifier? realtimeNotifier = null,
        TimeProvider? timeProvider = null,
        PendingMatchTimingOptions? pendingMatchTimingOptions = null,
        IPostCommitDispatcher? postCommitDispatcher = null)
    {
        _unitOfWork = unitOfWork;
        _notificationService = notificationService;
        _logger = logger;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _decisionCutoff = (pendingMatchTimingOptions ?? new PendingMatchTimingOptions()).ResolveDecisionCutoff();
        _postCommitDispatcher = postCommitDispatcher
            ?? new PostCommitDispatcher(unitOfWork, notificationService, realtimeNotifier);
    }

    public async Task<int> CompleteDueRidesAsync(
        TimeSpan gracePeriod,
        int batchSize = DefaultBatchSize,
        DateTime? utcNow = null,
        CancellationToken cancellationToken = default)
    {
        var nowUtc = utcNow ?? _timeProvider.GetUtcNow().UtcDateTime;
        var effectiveGrace = gracePeriod < TimeSpan.Zero ? TimeSpan.Zero : gracePeriod;
        var effectiveBatchSize = batchSize <= 0 ? DefaultBatchSize : Math.Min(batchSize, MaxBatchSize);
        var cutoffUtc = nowUtc - effectiveGrace;

        await RetryPendingReviewRemindersAsync(
            nowUtc,
            effectiveBatchSize,
            cancellationToken);

        var totalCompleted = await CompleteDueAcceptedRidesAsync(
            cutoffUtc,
            nowUtc,
            effectiveBatchSize,
            cancellationToken);

        var totalExpired = await ExpireOverdueSubmittedMatchesAsync(
            nowUtc,
            effectiveBatchSize,
            cancellationToken);

        await ClearExpiredLiveLocationsSafelyAsync(
            nowUtc,
            cancellationToken);

        await PublishExpiredWindowReviewsAsync(
            nowUtc,
            effectiveBatchSize,
            cancellationToken);

        return totalCompleted + totalExpired;
    }

    private async Task RetryPendingReviewRemindersAsync(
        DateTime nowUtc,
        int effectiveBatchSize,
        CancellationToken cancellationToken)
    {
        var attemptedIds = new HashSet<Guid>();

        for (var batchIndex = 0; batchIndex < MaxBatchesPerSweep; batchIndex++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var pendingRides = await _unitOfWork.Transports.GetPendingReviewRemindersAsync(
                nowUtc,
                effectiveBatchSize,
                cancellationToken);

            if (pendingRides.Count == 0)
            {
                break;
            }

            var processedInBatch = 0;
            foreach (var ride in pendingRides)
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (!attemptedIds.Add(ride.TransportId))
                {
                    continue;
                }

                if (await ProcessReviewRemindersForCompletedRideAsync(
                        ride,
                        nowUtc,
                        alreadyClaimed: false,
                        cancellationToken))
                {
                    processedInBatch++;
                }
            }

            if (pendingRides.Count < effectiveBatchSize || processedInBatch == 0)
            {
                break;
            }
        }
    }

    private async Task<bool> ProcessReviewRemindersForCompletedRideAsync(
        DueRideCompletionInfo ride,
        DateTime nowUtc,
        bool alreadyClaimed,
        CancellationToken cancellationToken)
    {
        if (!alreadyClaimed)
        {
            var claimed = await _postCommitDispatcher.RunUnitOfWorkQuerySafelyAsync(
                ct => _unitOfWork.Transports.TryClaimReviewRemindersAsync(
                    ride.TransportId,
                    nowUtc,
                    nowUtc + ReviewReminderHelper.ClaimLeaseDuration,
                    ct),
                fallback: false,
                $"Failed to claim review reminder processing for transport {ride.TransportId}.",
                _logger,
                cancellationToken);

            if (!claimed)
            {
                return false;
            }
        }

        return await ReviewReminderHelper.SendAndFinalizeClaimedReviewRemindersAsync(
            _unitOfWork,
            _notificationService,
            _logger,
            ride,
            nowUtc,
            CancellationToken.None);
    }

    private async Task<int> CompleteDueAcceptedRidesAsync(
        DateTime cutoffUtc,
        DateTime nowUtc,
        int effectiveBatchSize,
        CancellationToken cancellationToken)
    {
        var totalCompleted = 0;

        for (var batchIndex = 0; batchIndex < MaxBatchesPerSweep; batchIndex++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var dueRides = await _unitOfWork.Transports.GetDueForCompletionAsync(
                cutoffUtc,
                effectiveBatchSize,
                cancellationToken);

            if (dueRides.Count == 0)
            {
                break;
            }

            var transitionedInBatch = 0;
            foreach (var ride in dueRides)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var transitioned = await _unitOfWork.Transports.TryMarkAsCompletedAsync(
                    ride.TransportId,
                    nowUtc,
                    nowUtc + ReviewReminderHelper.ClaimLeaseDuration,
                    cancellationToken);

                if (!transitioned)
                {
                    continue;
                }

                transitionedInBatch++;
                totalCompleted++;

                await ExpireTripSharesSafelyAsync(
                    ride.TransportId,
                    nowUtc + TripShareService.PostTerminalGracePeriod,
                    CancellationToken.None);

                await ClearLiveLocationSafelyAsync(
                    ride.TransportOfferId,
                    nowUtc,
                    CancellationToken.None);

                await BroadcastMatchStatusChangedSafelyAsync(
                    [ride.PassengerUserId, ride.DriverUserId],
                    new MatchStatusChangedEvent(
                        ride.TransportId,
                        ride.TransportNeedId,
                        ride.TransportOfferId,
                        ETransportStatus.Completed.ToString(),
                        nowUtc),
                    CancellationToken.None);

                await ProcessReviewRemindersForCompletedRideAsync(
                    ride,
                    nowUtc,
                    alreadyClaimed: true,
                    CancellationToken.None);
            }

            if (dueRides.Count < effectiveBatchSize || transitionedInBatch == 0)
            {
                break;
            }
        }

        if (totalCompleted > 0)
        {
            _logger.LogInformation(
                "Automatically completed {CompletedCount} overdue accepted ride(s) with cutoff {CutoffUtc}.",
                totalCompleted,
                cutoffUtc);
        }

        return totalCompleted;
    }

    private async Task<int> ExpireOverdueSubmittedMatchesAsync(
        DateTime nowUtc,
        int effectiveBatchSize,
        CancellationToken cancellationToken)
    {
        var totalExpired = 0;
        var expiryStartAtCutoffUtc = nowUtc + _decisionCutoff;

        for (var batchIndex = 0; batchIndex < MaxBatchesPerSweep; batchIndex++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var overdueMatches = await _unitOfWork.Transports.GetOverdueSubmittedAsync(
                expiryStartAtCutoffUtc,
                effectiveBatchSize,
                cancellationToken);

            if (overdueMatches.Count == 0)
            {
                break;
            }

            var transitionedInBatch = 0;
            foreach (var match in overdueMatches)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var transitioned = await _unitOfWork.Transports.TryMarkAsExpiredAsync(
                    match.TransportId,
                    nowUtc,
                    cancellationToken);

                if (!transitioned)
                {
                    continue;
                }

                transitionedInBatch++;
                totalExpired++;

                await BroadcastMatchStatusChangedSafelyAsync(
                    [match.NeedUserId, match.OfferUserId],
                    new MatchStatusChangedEvent(
                        match.TransportId,
                        match.TransportNeedId,
                        match.TransportOfferId,
                        ETransportStatus.Expired.ToString(),
                        nowUtc),
                    CancellationToken.None);

                await SendExpirationNotificationSafelyAsync(match, CancellationToken.None);
            }

            if (overdueMatches.Count < effectiveBatchSize || transitionedInBatch == 0)
            {
                break;
            }
        }

        if (totalExpired > 0)
        {
            _logger.LogInformation(
                "Automatically expired {ExpiredCount} overdue submitted match(es) at {UtcNow}.",
                totalExpired,
                nowUtc);
        }

        return totalExpired;
    }

    private async Task PublishExpiredWindowReviewsAsync(
        DateTime nowUtc,
        int effectiveBatchSize,
        CancellationToken cancellationToken)
    {
        var windowCutoffUtc = nowUtc - ReviewService.ReviewSubmissionWindow;
        var totalPublished = 0;

        await _postCommitDispatcher.RunUnitOfWorkEffectSafelyAsync(
            async ct =>
            {
                for (var batchIndex = 0; batchIndex < MaxBatchesPerSweep; batchIndex++)
                {
                    ct.ThrowIfCancellationRequested();

                    var publishedInBatch = await _unitOfWork.Reviews.PublishExpiredWindowReviewsAsync(
                        windowCutoffUtc,
                        nowUtc,
                        effectiveBatchSize,
                        ct);

                    totalPublished += publishedInBatch;
                    if (publishedInBatch < effectiveBatchSize || publishedInBatch == 0)
                    {
                        break;
                    }
                }

                if (totalPublished > 0)
                {
                    _logger.LogInformation(
                        "Published {PublishedCount} review(s) whose 14-day blind window expired at {UtcNow}.",
                        totalPublished,
                        nowUtc);
                }
            },
            $"Failed to publish expired-window reviews at {nowUtc:O}.",
            _logger,
            cancellationToken);
    }

    private Task SendExpirationNotificationSafelyAsync(
        OverdueSubmittedMatchInfo match,
        CancellationToken cancellationToken)
    {
        if (match.SubmitterIsDeleted)
        {
            return Task.CompletedTask;
        }

        var isDriverOffer = match.SubmitterUserId == match.OfferUserId;
        var templateParams = new Dictionary<string, string>
        {
            ["cutoffMinutes"] = ((int)Math.Round(_decisionCutoff.TotalMinutes)).ToString(CultureInfo.InvariantCulture)
        };
        if (!string.IsNullOrWhiteSpace(match.OriginCity) && !string.IsNullOrWhiteSpace(match.DestinationCity))
        {
            templateParams["originCity"] = match.OriginCity.Trim();
            templateParams["destinationCity"] = match.DestinationCity.Trim();
        }

        var template = new NotificationTemplate(
            isDriverOffer ? NotificationContentKey.RideOfferExpired : NotificationContentKey.RideRequestExpired,
            templateParams);

        return _postCommitDispatcher.NotifyTemplatedSafelyAsync(
            match.SubmitterUserId,
            ENotificationType.RideUpdated,
            template,
            "/my-schedule",
            match.TransportId,
            _logger,
            $"Failed to send expiration notification for submitted transport {match.TransportId}.",
            cancellationToken);
    }

    private Task BroadcastMatchStatusChangedSafelyAsync(
        IReadOnlyCollection<Guid> participantUserIds,
        MatchStatusChangedEvent matchStatusChanged,
        CancellationToken cancellationToken) =>
        _postCommitDispatcher.BroadcastMatchStatusChangedSafelyAsync(
            participantUserIds,
            matchStatusChanged,
            _logger,
            cancellationToken);

    private Task<bool> ExpireTripSharesSafelyAsync(
        Guid transportId,
        DateTime maxExpiresAtUtc,
        CancellationToken cancellationToken) =>
        _postCommitDispatcher.RunUnitOfWorkEffectSafelyAsync(
            async ct =>
            {
                var updated = await _unitOfWork.TripShares.ExpireActiveForTransportsAsync(
                    [transportId],
                    maxExpiresAtUtc,
                    ct);
                if (updated > 0)
                {
                    await _unitOfWork.SaveChangesAsync(ct);
                }
            },
            $"Failed to expire trip shares for completed transport {transportId}.",
            _logger,
            cancellationToken);

    private Task<bool> ClearLiveLocationSafelyAsync(
        Guid transportOfferId,
        DateTime nowUtc,
        CancellationToken cancellationToken)
    {
        if (transportOfferId == Guid.Empty)
        {
            return Task.FromResult(false);
        }

        return _postCommitDispatcher.RunUnitOfWorkEffectSafelyAsync(
            ct => _unitOfWork.TransportOffers.ClearLiveLocationIfNoAcceptedMatchesAsync(
                [transportOfferId],
                nowUtc,
                ct),
            $"Failed to clear live location for completed transport offer {transportOfferId}.",
            _logger,
            cancellationToken);
    }

    private Task<bool> ClearExpiredLiveLocationsSafelyAsync(
        DateTime nowUtc,
        CancellationToken cancellationToken) =>
        _postCommitDispatcher.RunUnitOfWorkEffectSafelyAsync(
            ct => _unitOfWork.TransportOffers.ClearExpiredLiveLocationsAsync(nowUtc, ct),
            $"Failed to clear expired live locations at {nowUtc:O}.",
            _logger,
            cancellationToken);
}
using System.Text;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using RideShare.Application.Common;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Moderation;
using RideShare.Application.DTOs.Transport;
using RideShare.Application.Helpers;
using RideShare.Application.Interfaces;
using RideShare.Application.Validators;
using RideShare.Domain.Entities;
using RideShare.Domain.Enums;

namespace RideShare.Application.Services;

public class ModerationService : IModerationService
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly IMatchLifecycleService _matchLifecycleService;
    private readonly IIdentityAdminGateway? _identityAdminGateway;
    private readonly ISessionRevocationService _sessionRevocationService;
    private readonly INotificationService? _notificationService;
    private readonly IRealtimeNotifier _realtimeNotifier;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<ModerationService> _logger;

    public ModerationService(
        IUnitOfWork unitOfWork,
        IMatchLifecycleService matchLifecycleService,
        IRealtimeSessionRevoker? realtimeSessionRevoker = null,
        INotificationService? notificationService = null,
        IRealtimeNotifier? realtimeNotifier = null,
        TimeProvider? timeProvider = null,
        ILogger<ModerationService>? logger = null,
        IIdentityAdminGateway? identityAdminGateway = null,
        ISessionRevocationService? sessionRevocationService = null)
    {
        _unitOfWork = unitOfWork;
        _matchLifecycleService = matchLifecycleService;
        _identityAdminGateway = identityAdminGateway;
        _notificationService = notificationService;
        _realtimeNotifier = realtimeNotifier ?? NullRealtimeNotifier.Instance;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _logger = logger ?? NullLogger<ModerationService>.Instance;
        _sessionRevocationService = sessionRevocationService
            ?? new SessionRevocationService(unitOfWork, realtimeSessionRevoker, _timeProvider, _logger);
    }

    public async Task<ServiceResult<ReportModel>> CreateReportAsync(
        CreateReportRequest request,
        Guid reporterUserId,
        CancellationToken cancellationToken = default)
    {
        if (!EnumParsingHelper.TryParseNamed<EReportCategory>(request.Category, out var parsedCategory))
        {
            return ServiceResult.BadRequest<ReportModel>(
                "Category must be one of: Harassment, UnsafeBehavior, SpamScam, NoShow, Other.");
        }

        var sanitizedReason = SanitizeText(request.Reason);
        if (string.IsNullOrWhiteSpace(sanitizedReason))
        {
            return ServiceResult.BadRequest<ReportModel>("Report reason is required.");
        }

        if (sanitizedReason.Length > CreateReportRequestValidator.MaxReasonLength)
        {
            return ServiceResult.BadRequest<ReportModel>(
                $"Report reason cannot exceed {CreateReportRequestValidator.MaxReasonLength} characters.");
        }

        if (request.TargetAdId.HasValue && request.TargetReviewId.HasValue)
        {
            return ServiceResult.BadRequest<ReportModel>("Cannot specify both a target listing and a target review.");
        }

        Report report;
        if (request.TargetReviewId.HasValue)
        {
            var review = await _unitOfWork.Reviews.GetByIdAsync(request.TargetReviewId.Value, cancellationToken);
            if (review == null)
            {
                return ServiceResult.NotFound<ReportModel>("Target review not found.");
            }

            if (review.ReviewerId == reporterUserId)
            {
                return ServiceResult.BadRequest<ReportModel>("You cannot report your own review.");
            }

            report = Report.CreateForReview(
                reporterUserId,
                request.TargetReviewId.Value,
                review.ReviewerId,
                parsedCategory,
                sanitizedReason);
        }
        else if (request.TargetAdId.HasValue)
        {
            EReportTargetAdType targetAdType;
            Guid targetOwnerUserId;
            if (string.Equals(request.TargetAdType, "Need", StringComparison.OrdinalIgnoreCase))
            {
                targetAdType = EReportTargetAdType.Need;
                var need = await _unitOfWork.TransportNeeds.GetActiveEntityByIdAsync(request.TargetAdId.Value, cancellationToken);
                if (need == null || !need.IsAd)
                {
                    return ServiceResult.NotFound<ReportModel>("Target ride need listing not found.");
                }

                if (need.UserId == reporterUserId)
                {
                    return ServiceResult.BadRequest<ReportModel>("You cannot report your own listing.");
                }

                targetOwnerUserId = need.UserId;
            }
            else if (string.Equals(request.TargetAdType, "Offer", StringComparison.OrdinalIgnoreCase))
            {
                targetAdType = EReportTargetAdType.Offer;
                var offer = await _unitOfWork.TransportOffers.GetActiveEntityByIdAsync(request.TargetAdId.Value, cancellationToken);
                if (offer == null || !offer.IsAd)
                {
                    return ServiceResult.NotFound<ReportModel>("Target ride offer listing not found.");
                }

                if (offer.UserId == reporterUserId)
                {
                    return ServiceResult.BadRequest<ReportModel>("You cannot report your own listing.");
                }

                targetOwnerUserId = offer.UserId;
            }
            else
            {
                return ServiceResult.BadRequest<ReportModel>("TargetAdType must be 'Need' or 'Offer'.");
            }

            report = Report.CreateForAd(
                reporterUserId,
                request.TargetAdId.Value,
                targetAdType,
                targetOwnerUserId,
                parsedCategory,
                sanitizedReason);
        }
        else if (request.TargetUserId.HasValue)
        {
            if (request.TargetUserId.Value == reporterUserId)
            {
                return ServiceResult.BadRequest<ReportModel>("You cannot report yourself.");
            }

            if (!await _unitOfWork.Reports.ActiveUserExistsAsync(request.TargetUserId.Value, cancellationToken))
            {
                return ServiceResult.NotFound<ReportModel>("Target user not found.");
            }

            report = Report.CreateForUser(
                reporterUserId,
                request.TargetUserId.Value,
                parsedCategory,
                sanitizedReason);
        }
        else
        {
            return ServiceResult.BadRequest<ReportModel>("Either a target user, target listing, or target review must be specified.");
        }

        _unitOfWork.Reports.Add(report);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        var dto = await _unitOfWork.Reports.GetDtoByIdAsync(report.Id, CancellationToken.None);
        return ServiceResult.Ok(dto!);
    }

    public Task<PagedResult<ReportModel>> GetReportsAsync(
        string? status = null,
        int page = PaginationParams.DefaultPage,
        int pageSize = PaginationParams.DefaultPageSize,
        string? category = null,
        CancellationToken cancellationToken = default)
    {
        EReportStatus? parsedStatus = null;
        if (!string.IsNullOrWhiteSpace(status) && EnumParsingHelper.TryParseNamed<EReportStatus>(status, out var parsed))
        {
            parsedStatus = parsed;
        }

        EReportCategory? parsedCategory = null;
        if (!string.IsNullOrWhiteSpace(category) && EnumParsingHelper.TryParseNamed<EReportCategory>(category, out var parsedCat))
        {
            parsedCategory = parsedCat;
        }

        var (normalizedPage, normalizedPageSize) = PaginationParams.Normalize(page, pageSize);
        return _unitOfWork.Reports.GetAllAsync(parsedStatus, normalizedPage, normalizedPageSize, parsedCategory, cancellationToken);
    }

    private sealed record ResolveReportPostCommitInfo(
        Guid ReportId,
        Guid? NotifyUserId,
        NotificationTemplate? NotifyTemplate,
        Guid? RelatedTransportId,
        Guid? CooldownUserId,
        NotificationTemplate? CooldownTemplate,
        MatchStatusChangedEvent? MatchStatusEvent,
        IReadOnlyCollection<Guid>? BroadcastUserIds);

    public async Task<ServiceResult<ReportModel>> ResolveReportAsync(
        Guid reportId,
        ResolveReportRequest request,
        Guid adminUserId,
        CancellationToken cancellationToken = default)
    {
        if (!Enum.TryParse<EReportStatus>(request.Status, ignoreCase: true, out var parsedStatus)
            || (parsedStatus != EReportStatus.Resolved && parsedStatus != EReportStatus.Dismissed))
        {
            return ServiceResult.BadRequest<ReportModel>("Status must be 'Resolved' or 'Dismissed'.");
        }

        var note = SanitizeText(request.ResolutionNote);
        if (note != null && note.Length > ResolveReportRequestValidator.MaxResolutionNoteLength)
        {
            return ServiceResult.BadRequest<ReportModel>(
                $"Resolution note cannot exceed {ResolveReportRequestValidator.MaxResolutionNoteLength} characters.");
        }

        var outcome = await _unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            var report = await _unitOfWork.Reports.GetByIdAsync(reportId, ct);
            if (report == null)
            {
                return (
                    Failure: ServiceResult.NotFound<ReportModel>("Report not found."),
                    PostCommit: (ResolveReportPostCommitInfo?)null);
            }

            Transport? transport = null;
            if (report.Category == EReportCategory.NoShow && report.TransportId.HasValue)
            {
                transport = await _unitOfWork.Transports.GetByIdForDecisionAsync(report.TransportId.Value, ct);
                if (transport != null)
                {
                    // Acquire TransportNeed/TransportOffer -> Transports locks before Reports to match DisputeNoShowAsync lock order.
                    await _unitOfWork.Transports.LockParentListingForDecisionAsync(transport, ct);
                    if (transport.IsDeleted)
                    {
                        transport = null;
                    }
                }
            }

            await _unitOfWork.Reports.LockForUpdateAsync(report, ct);
            if (report.IsDeleted)
            {
                return (
                    Failure: ServiceResult.NotFound<ReportModel>("Report not found."),
                    PostCommit: (ResolveReportPostCommitInfo?)null);
            }

            if (report.Status != EReportStatus.Open)
            {
                return (
                    Failure: ServiceResult.Conflict<ReportModel>(
                        $"Report has already been {report.Status.ToString().ToLowerInvariant()}."),
                    PostCommit: (ResolveReportPostCommitInfo?)null);
            }

            var utcNow = _timeProvider.GetUtcNow().UtcDateTime;
            var wasDisputed = report.DisputedAt.HasValue;

            if (parsedStatus == EReportStatus.Resolved)
            {
                report.Resolve(adminUserId, note, utcNow);
            }
            else
            {
                report.Dismiss(adminUserId, note, utcNow);
            }

            Guid? notifyUserId = null;
            NotificationTemplate? notifyTemplate = null;
            Guid? relatedTransportId = null;
            Guid? cooldownUserId = null;
            NotificationTemplate? cooldownTemplate = null;
            MatchStatusChangedEvent? matchStatusEvent = null;
            IReadOnlyCollection<Guid>? broadcastUserIds = null;

            if (report.Category == EReportCategory.NoShow && report.TransportId.HasValue)
            {
                Guid? accusedUserId = transport != null
                    && transport.NoShowReportedByUserId.HasValue
                    && transport.TransportNeed != null
                    && transport.TransportOffer != null
                    ? (transport.NoShowReportedByUserId.Value == transport.TransportNeed.UserId
                        ? transport.TransportOffer.UserId
                        : transport.TransportNeed.UserId)
                    : report.TargetUserId;

                if (parsedStatus == EReportStatus.Dismissed)
                {
                    if (transport != null && transport.Status == ETransportStatus.NoShow)
                    {
                        var restored = await _unitOfWork.Transports.TryRestoreCompletedFromNoShowAsync(transport, utcNow, ct);
                        if (restored && transport.TransportNeed != null && transport.TransportOffer != null)
                        {
                            broadcastUserIds = transport.TransportNeed.UserId == transport.TransportOffer.UserId
                                ? [transport.TransportNeed.UserId]
                                : [transport.TransportNeed.UserId, transport.TransportOffer.UserId];
                            matchStatusEvent = new MatchStatusChangedEvent(
                                transport.Id,
                                transport.TransportNeedId,
                                transport.TransportOfferId,
                                ETransportStatus.Completed.ToString(),
                                utcNow);
                        }
                    }

                    await _unitOfWork.SaveChangesAsync(ct);

                    if (accusedUserId.HasValue)
                    {
                        var remainingCount = await _unitOfWork.Transports.GetConfirmedNoShowCountInWindowAsync(
                            accusedUserId.Value,
                            utcNow - NoShowPolicyHelper.RollingWindow,
                            ct);
                        if (remainingCount < NoShowPolicyHelper.CooldownThreshold)
                        {
                            await _unitOfWork.Users.SetNoShowCooldownUntilAsync(accusedUserId.Value, null, ct);
                        }

                        notifyUserId = accusedUserId.Value;
                        relatedTransportId = report.TransportId.Value;
                        var noteParams = string.IsNullOrWhiteSpace(note)
                            ? new Dictionary<string, string>()
                            : new Dictionary<string, string> { ["note"] = note };
                        notifyTemplate = new NotificationTemplate(NotificationContentKey.NoShowDismissed, noteParams);
                    }
                }
                else
                {
                    await _unitOfWork.SaveChangesAsync(ct);

                    if (wasDisputed
                        && accusedUserId.HasValue
                        && (transport == null || transport.Status == ETransportStatus.NoShow))
                    {
                        var confirmedCount = await _unitOfWork.Transports.GetConfirmedNoShowCountInWindowAsync(
                            accusedUserId.Value,
                            utcNow - NoShowPolicyHelper.RollingWindow,
                            ct);
                        if (confirmedCount >= NoShowPolicyHelper.CooldownThreshold)
                        {
                            var existingCooldown = await _unitOfWork.Users.GetNoShowCooldownUntilAsync(accusedUserId.Value, ct);
                            var cooldownUntil = utcNow + NoShowPolicyHelper.CooldownDuration;
                            await _unitOfWork.Users.SetNoShowCooldownUntilAsync(accusedUserId.Value, cooldownUntil, ct);
                            if (!NoShowPolicyHelper.IsCooldownActive(existingCooldown, utcNow))
                            {
                                cooldownUserId = accusedUserId.Value;
                                relatedTransportId = report.TransportId.Value;
                                cooldownTemplate = new NotificationTemplate(
                                    NotificationContentKey.NoShowCooldownWarning,
                                    new Dictionary<string, string>
                                    {
                                        ["untilUtc"] = $"{cooldownUntil:yyyy-MM-dd HH:mm} UTC"
                                    });
                            }
                        }
                    }
                }
            }
            else
            {
                await _unitOfWork.SaveChangesAsync(ct);
            }

            return (
                Failure: (ServiceResult<ReportModel>?)null,
                PostCommit: new ResolveReportPostCommitInfo(
                    report.Id,
                    notifyUserId,
                    notifyTemplate,
                    relatedTransportId,
                    cooldownUserId,
                    cooldownTemplate,
                    matchStatusEvent,
                    broadcastUserIds));
        }, cancellationToken);

        if (outcome.Failure != null)
        {
            return outcome.Failure;
        }

        var postCommit = outcome.PostCommit!;
        if (_notificationService != null && postCommit.NotifyUserId.HasValue && postCommit.NotifyTemplate != null)
        {
            await NotifySafelyAsync(
                postCommit.NotifyUserId.Value,
                postCommit.NotifyTemplate,
                "/my-schedule",
                postCommit.RelatedTransportId);
        }

        if (_notificationService != null && postCommit.CooldownUserId.HasValue && postCommit.CooldownTemplate != null)
        {
            await NotifySafelyAsync(
                postCommit.CooldownUserId.Value,
                postCommit.CooldownTemplate,
                "/my-schedule",
                postCommit.RelatedTransportId);
        }

        if (postCommit.MatchStatusEvent != null && postCommit.BroadcastUserIds != null)
        {
            try
            {
                await _realtimeNotifier.NotifyMatchStatusChangedAsync(
                    postCommit.BroadcastUserIds,
                    postCommit.MatchStatusEvent,
                    CancellationToken.None);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(
                    ex,
                    "Failed to broadcast realtime status change after resolving report {ReportId}.",
                    postCommit.ReportId);
            }
        }

        var dto = await _unitOfWork.Reports.GetDtoByIdAsync(postCommit.ReportId, CancellationToken.None);
        return ServiceResult.Ok(dto!);
    }

    private async Task NotifySafelyAsync(
        Guid recipientUserId,
        NotificationTemplate template,
        string linkUrl,
        Guid? relatedTransportId)
    {
        if (_notificationService == null)
        {
            return;
        }

        try
        {
            await _notificationService.NotifyTemplatedAsync(
                recipientUserId,
                ENotificationType.RideUpdated,
                template,
                linkUrl,
                relatedTransportId,
                CancellationToken.None);
        }
        catch (Exception ex)
        {
            _unitOfWork.ClearChangeTracker();
            _logger.LogWarning(
                ex,
                "Failed post-commit moderation notification for user {RecipientUserId}.",
                recipientUserId);
        }
    }

    public async Task<ServiceResult> DeleteReviewAsync(
        Guid reviewId,
        Guid? actingAdminUserId = null,
        CancellationToken cancellationToken = default)
    {
        var review = await _unitOfWork.Reviews.GetByIdAsync(reviewId, cancellationToken);
        if (review == null)
        {
            return ServiceResult.NotFound("Review not found.");
        }

        review.ModerateRemoval(_timeProvider.GetUtcNow().UtcDateTime, actingAdminUserId);
        await _unitOfWork.SaveChangesAsync(cancellationToken);
        if (actingAdminUserId.HasValue)
        {
            _logger.LogInformation("Admin {AdminId} moderated and deleted review {ReviewId}", actingAdminUserId.Value, reviewId);
        }

        return ServiceResult.Ok();
    }

    public async Task<ServiceResult<AdminUserModel>> ClearNoShowCooldownAsync(
        Guid targetUserId,
        Guid? actingAdminUserId = null,
        CancellationToken cancellationToken = default)
    {
        var gateway = _identityAdminGateway
            ?? throw new InvalidOperationException("IIdentityAdminGateway is required for user moderation operations.");

        var userResult = await gateway.GetAdminUserAsync(targetUserId, cancellationToken);
        if (!userResult.IsSuccess)
        {
            return userResult;
        }

        await _unitOfWork.Users.SetNoShowCooldownUntilAsync(targetUserId, null, cancellationToken);
        var model = userResult.Data!;
        model.NoShowCooldownUntilUtc = null;

        if (actingAdminUserId.HasValue)
        {
            _logger.LogInformation(
                "Admin {AdminId} cleared no-show cooldown for user {TargetUserId}",
                actingAdminUserId.Value,
                targetUserId);
        }

        return ServiceResult.Ok(model);
    }

    public Task<ServiceResult> HideAdAsync(
        string adType,
        Guid adId,
        CancellationToken cancellationToken = default)
    {
        if (string.Equals(adType, "Need", StringComparison.OrdinalIgnoreCase))
        {
            return HideAdCoreAsync(
                adId,
                ct => _unitOfWork.TransportNeeds.GetActiveEntityForDeleteAsync(adId, ct),
                (need, ct) => _unitOfWork.TransportNeeds.LockForUpdateAsync(need, ct),
                need => need.IsDeleted,
                need => need.UserId,
                (id, utcNow, ct) => _unitOfWork.Transports.GetCancellableMatchInfosForNeedAsync(id, utcNow, ct),
                need => _unitOfWork.TransportNeeds.Remove(need),
                "Ride need listing not found.",
                cancellationToken);
        }

        if (string.Equals(adType, "Offer", StringComparison.OrdinalIgnoreCase))
        {
            return HideAdCoreAsync(
                adId,
                ct => _unitOfWork.TransportOffers.GetActiveEntityForDeleteAsync(adId, ct),
                (offer, ct) => _unitOfWork.TransportOffers.LockForUpdateAsync(offer, ct),
                offer => offer.IsDeleted,
                offer => offer.UserId,
                (id, utcNow, ct) => _unitOfWork.Transports.GetCancellableMatchInfosForOfferAsync(id, utcNow, ct),
                offer => _unitOfWork.TransportOffers.Remove(offer),
                "Ride offer listing not found.",
                cancellationToken);
        }

        return Task.FromResult(ServiceResult.BadRequest("adType must be 'Need' or 'Offer'."));
    }

    private async Task<ServiceResult> HideAdCoreAsync<TAd>(
        Guid adId,
        Func<CancellationToken, Task<TAd?>> loadForDeleteAsync,
        Func<TAd, CancellationToken, Task> lockForUpdateAsync,
        Func<TAd, bool> isDeleted,
        Func<TAd, Guid> getOwnerUserId,
        Func<Guid, DateTime, CancellationToken, Task<IReadOnlyList<ActiveMatchCascadeInfo>>> getCancellableMatchesAsync,
        Action<TAd> removeEntity,
        string notFoundMessage,
        CancellationToken cancellationToken)
        where TAd : class
    {
        var outcome = await _unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            var entity = await loadForDeleteAsync(ct);
            if (entity == null)
            {
                return (Found: false, Cascade: MatchCascadeResult.Empty);
            }

            await lockForUpdateAsync(entity, ct);
            if (isDeleted(entity))
            {
                return (Found: false, Cascade: MatchCascadeResult.Empty);
            }

            var cancellableMatches = await getCancellableMatchesAsync(adId, _timeProvider.GetUtcNow().UtcDateTime, ct);
            var cascade = await _matchLifecycleService.CancelMatchesForDeletedAdAsync(
                cancellableMatches,
                getOwnerUserId(entity),
                "Ride listing was removed by moderation.",
                "the listing was removed by moderation.",
                cancelledAtUtc: null,
                customCancellationReason: null,
                attributeToOwner: false,
                ct);

            removeEntity(entity);
            await _unitOfWork.SaveChangesAsync(ct);
            return (Found: true, Cascade: cascade);
        }, cancellationToken);

        if (!outcome.Found)
        {
            return ServiceResult.NotFound(notFoundMessage);
        }

        await _matchLifecycleService.DispatchCancellationNotificationsAsync(outcome.Cascade, CancellationToken.None);
        return ServiceResult.Ok();
    }

    public Task<PagedResult<AdminUserModel>> GetUsersAsync(
        string? search = null,
        int page = PaginationParams.DefaultPage,
        int pageSize = PaginationParams.DefaultPageSize,
        CancellationToken cancellationToken = default)
    {
        var (normalizedPage, normalizedPageSize) = PaginationParams.Normalize(page, pageSize);
        return _unitOfWork.Reports.GetUsersAsync(search, normalizedPage, normalizedPageSize, cancellationToken);
    }

    public async Task<ServiceResult<AdminUserModel>> LockUserAsync(
        Guid targetUserId,
        Guid actingAdminUserId,
        CancellationToken cancellationToken = default)
    {
        if (targetUserId == actingAdminUserId)
        {
            return ServiceResult.BadRequest<AdminUserModel>("You cannot lock your own account.");
        }

        var gateway = _identityAdminGateway
            ?? throw new InvalidOperationException("IIdentityAdminGateway is required for user moderation operations.");

        var txResult = await _unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            var lockResult = await gateway.LockUserAsync(targetUserId, ct);
            if (!lockResult.IsSuccess)
            {
                return lockResult.ToFailure<LockUserTxOutcome>();
            }

            var now = _timeProvider.GetUtcNow().UtcDateTime;
            await _sessionRevocationService.RevokeAllUserSessionsPersistenceAsync(targetUserId, now, ct);

            var cascade = await _matchLifecycleService.CancelActiveMatchesAndFutureAdsForUserAsync(
                targetUserId,
                now,
                "Participant account was suspended.",
                "the other participant's account was suspended.",
                ct);
            await _unitOfWork.SaveChangesAsync(ct);

            return ServiceResult.Ok(new LockUserTxOutcome(lockResult.Data, cascade));
        }, cancellationToken);

        if (!txResult.IsSuccess)
        {
            return txResult.ToFailure<AdminUserModel>();
        }

        await _sessionRevocationService.DisconnectUserSafelyAsync(targetUserId, CancellationToken.None);

        await _matchLifecycleService.DispatchCancellationNotificationsAsync(txResult.Data.Cascade, CancellationToken.None);
        _logger.LogInformation("Admin {AdminId} locked user {TargetUserId}", actingAdminUserId, targetUserId);
        return ServiceResult.Ok(txResult.Data.Model);
    }

    public async Task<ServiceResult<AdminUserModel>> UnlockUserAsync(
        Guid targetUserId,
        Guid actingAdminUserId,
        CancellationToken cancellationToken = default)
    {
        var gateway = _identityAdminGateway
            ?? throw new InvalidOperationException("IIdentityAdminGateway is required for user moderation operations.");

        var result = await gateway.UnlockUserAsync(targetUserId, cancellationToken);
        if (result.IsSuccess)
        {
            _logger.LogInformation("Admin {AdminId} unlocked user {TargetUserId}", actingAdminUserId, targetUserId);
        }

        return result;
    }

    private sealed record LockUserTxOutcome(AdminUserModel Model, MatchCascadeResult Cascade);

    private static string? SanitizeText(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        var normalized = raw.Replace("\r\n", "\n").Replace('\r', '\n');
        var sb = new StringBuilder(normalized.Length);
        foreach (var ch in normalized)
        {
            if (ch == '\n' || !char.IsControl(ch))
            {
                sb.Append(ch);
            }
        }

        var trimmed = sb.ToString().Trim();
        return trimmed.Length == 0 ? null : trimmed;
    }
}
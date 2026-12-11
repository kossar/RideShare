using System.Text;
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
    private readonly IRealtimeSessionRevoker _realtimeSessionRevoker;

    public ModerationService(
        IUnitOfWork unitOfWork,
        IMatchLifecycleService matchLifecycleService,
        IRealtimeSessionRevoker? realtimeSessionRevoker = null)
    {
        _unitOfWork = unitOfWork;
        _matchLifecycleService = matchLifecycleService;
        _realtimeSessionRevoker = realtimeSessionRevoker ?? NullRealtimeSessionRevoker.Instance;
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

        Guid? resolvedTargetUserId = request.TargetUserId;
        string? normalizedAdType = null;

        if (request.TargetAdId.HasValue)
        {
            if (string.Equals(request.TargetAdType, "Need", StringComparison.OrdinalIgnoreCase))
            {
                normalizedAdType = "Need";
                var need = await _unitOfWork.TransportNeeds.GetActiveEntityByIdAsync(request.TargetAdId.Value, cancellationToken);
                if (need == null || !need.IsAd)
                {
                    return ServiceResult.NotFound<ReportModel>("Target ride need listing not found.");
                }

                if (need.UserId == reporterUserId)
                {
                    return ServiceResult.BadRequest<ReportModel>("You cannot report your own listing.");
                }

                resolvedTargetUserId = need.UserId;
            }
            else if (string.Equals(request.TargetAdType, "Offer", StringComparison.OrdinalIgnoreCase))
            {
                normalizedAdType = "Offer";
                var offer = await _unitOfWork.TransportOffers.GetActiveEntityByIdAsync(request.TargetAdId.Value, cancellationToken);
                if (offer == null || !offer.IsAd)
                {
                    return ServiceResult.NotFound<ReportModel>("Target ride offer listing not found.");
                }

                if (offer.UserId == reporterUserId)
                {
                    return ServiceResult.BadRequest<ReportModel>("You cannot report your own listing.");
                }

                resolvedTargetUserId = offer.UserId;
            }
            else
            {
                return ServiceResult.BadRequest<ReportModel>("TargetAdType must be 'Need' or 'Offer'.");
            }
        }
        else if (resolvedTargetUserId.HasValue)
        {
            if (resolvedTargetUserId.Value == reporterUserId)
            {
                return ServiceResult.BadRequest<ReportModel>("You cannot report yourself.");
            }

            if (!await _unitOfWork.Reports.ActiveUserExistsAsync(resolvedTargetUserId.Value, cancellationToken))
            {
                return ServiceResult.NotFound<ReportModel>("Target user not found.");
            }
        }

        if (resolvedTargetUserId.HasValue && resolvedTargetUserId.Value == reporterUserId)
        {
            return ServiceResult.BadRequest<ReportModel>("You cannot report yourself.");
        }

        var report = new Report
        {
            ReporterId = reporterUserId,
            TargetUserId = resolvedTargetUserId,
            TargetAdId = request.TargetAdId,
            TargetAdType = normalizedAdType,
            Category = parsedCategory,
            Reason = sanitizedReason,
            Status = EReportStatus.Open
        };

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

    public async Task<ServiceResult<ReportModel>> ResolveReportAsync(
        Guid reportId,
        ResolveReportRequest request,
        Guid adminUserId,
        CancellationToken cancellationToken = default)
    {
        var report = await _unitOfWork.Reports.GetByIdAsync(reportId, cancellationToken);
        if (report == null)
        {
            return ServiceResult.NotFound<ReportModel>("Report not found.");
        }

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

        report.Status = parsedStatus;
        report.ResolutionNote = note;
        report.ResolvedByUserId = adminUserId;
        report.ResolvedAt = DateTime.UtcNow;

        await _unitOfWork.SaveChangesAsync(cancellationToken);

        var dto = await _unitOfWork.Reports.GetDtoByIdAsync(report.Id, CancellationToken.None);
        return ServiceResult.Ok(dto!);
    }

    public Task<ServiceResult<bool>> HideAdAsync(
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

        return Task.FromResult(ServiceResult.BadRequest<bool>("adType must be 'Need' or 'Offer'."));
    }

    private async Task<ServiceResult<bool>> HideAdCoreAsync<TAd>(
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

            var cancellableMatches = await getCancellableMatchesAsync(adId, DateTime.UtcNow, ct);
            var cascade = await _matchLifecycleService.CancelMatchesForDeletedAdAsync(
                cancellableMatches,
                getOwnerUserId(entity),
                "Ride listing was removed by moderation.",
                "the listing was removed by moderation.",
                ct);

            removeEntity(entity);
            await _unitOfWork.SaveChangesAsync(ct);
            return (Found: true, Cascade: cascade);
        }, cancellationToken);

        if (!outcome.Found)
        {
            return ServiceResult.NotFound<bool>(notFoundMessage);
        }

        await _matchLifecycleService.DispatchCancellationNotificationsAsync(outcome.Cascade, cancellationToken);
        return ServiceResult.Ok(true);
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

    public async Task<ServiceResult<AdminUserModel>> ExecuteLockUserAsync(
        Guid targetUserId,
        Func<CancellationToken, Task<ServiceResult<AdminUserModel>>> lockIdentityAsync,
        CancellationToken cancellationToken = default)
    {
        (ServiceResult<AdminUserModel> Result, MatchCascadeResult Cascade) outcome;
        try
        {
            outcome = await _unitOfWork.ExecuteInTransactionAsync(async ct =>
            {
                var lockResult = await lockIdentityAsync(ct);
                if (lockResult.Outcome != ServiceOutcome.Success)
                {
                    throw new LockUserRollbackException(lockResult);
                }

                var now = DateTime.UtcNow;
                await _unitOfWork.RefreshTokens.RevokeAllForUserAsync(targetUserId, now, ct);
                await _unitOfWork.UserDevices.SoftDeleteByUserIdAsync(targetUserId, now, ct);

                var cascade = await _matchLifecycleService.CancelActiveMatchesAndFutureAdsForUserAsync(
                    targetUserId,
                    now,
                    "Participant account was suspended.",
                    "the other participant's account was suspended.",
                    ct);
                await _unitOfWork.SaveChangesAsync(ct);

                return (Result: lockResult, Cascade: cascade);
            }, cancellationToken);
        }
        catch (LockUserRollbackException ex)
        {
            return ex.Result;
        }

        await _realtimeSessionRevoker.DisconnectUserAsync(targetUserId, cancellationToken);
        await _matchLifecycleService.DispatchCancellationNotificationsAsync(outcome.Cascade, cancellationToken);
        return outcome.Result;
    }

    private sealed class LockUserRollbackException(ServiceResult<AdminUserModel> result) : Exception
    {
        public ServiceResult<AdminUserModel> Result { get; } = result;
    }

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
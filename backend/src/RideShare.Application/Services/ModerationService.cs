using System.Text;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Moderation;
using RideShare.Application.DTOs.Transport;
using RideShare.Application.Interfaces;
using RideShare.Application.Validators;
using RideShare.Domain.Entities;
using RideShare.Domain.Enums;

namespace RideShare.Application.Services;

public class ModerationService : IModerationService
{
    private const int DefaultLimit = 50;
    private const int MaxLimit = 100;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IMatchLifecycleService _matchLifecycleService;

    public ModerationService(IUnitOfWork unitOfWork, IMatchLifecycleService matchLifecycleService)
    {
        _unitOfWork = unitOfWork;
        _matchLifecycleService = matchLifecycleService;
    }

    public async Task<ServiceResult<ReportModel>> CreateReportAsync(
        CreateReportRequest request,
        Guid reporterUserId,
        CancellationToken cancellationToken = default)
    {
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
            Reason = sanitizedReason,
            Status = EReportStatus.Open
        };

        _unitOfWork.Reports.Add(report);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        var dto = await _unitOfWork.Reports.GetDtoByIdAsync(report.Id, cancellationToken);
        return ServiceResult.Ok(dto!);
    }

    public Task<IReadOnlyList<ReportModel>> GetReportsAsync(
        string? status = null,
        int limit = DefaultLimit,
        CancellationToken cancellationToken = default)
    {
        EReportStatus? parsedStatus = null;
        if (!string.IsNullOrWhiteSpace(status) && Enum.TryParse<EReportStatus>(status, ignoreCase: true, out var parsed))
        {
            parsedStatus = parsed;
        }

        var clampedLimit = limit <= 0 ? DefaultLimit : Math.Min(limit, MaxLimit);
        return _unitOfWork.Reports.GetAllAsync(parsedStatus, clampedLimit, cancellationToken);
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

        var dto = await _unitOfWork.Reports.GetDtoByIdAsync(report.Id, cancellationToken);
        return ServiceResult.Ok(dto!);
    }

    public async Task<ServiceResult<bool>> HideAdAsync(
        string adType,
        Guid adId,
        CancellationToken cancellationToken = default)
    {
        if (string.Equals(adType, "Need", StringComparison.OrdinalIgnoreCase))
        {
            var outcome = await _unitOfWork.ExecuteInTransactionAsync(async ct =>
            {
                var need = await _unitOfWork.TransportNeeds.GetActiveEntityForDeleteAsync(adId, ct);
                if (need == null)
                {
                    return (Found: false, Cascade: MatchCascadeResult.Empty);
                }

                var activeMatches = await _unitOfWork.Transports.GetActiveMatchInfosForNeedAsync(need.Id, ct);
                var cascade = await _matchLifecycleService.CancelMatchesForDeletedAdAsync(
                    activeMatches,
                    need.UserId,
                    "Ride listing was removed by moderation.",
                    "the listing was removed by moderation.",
                    ct);

                _unitOfWork.TransportNeeds.Remove(need);
                await _unitOfWork.SaveChangesAsync(ct);
                return (Found: true, Cascade: cascade);
            }, cancellationToken);

            if (!outcome.Found)
            {
                return ServiceResult.NotFound<bool>("Ride need listing not found.");
            }

            await _matchLifecycleService.DispatchCancellationNotificationsAsync(outcome.Cascade, cancellationToken);
            return ServiceResult.Ok(true);
        }

        if (string.Equals(adType, "Offer", StringComparison.OrdinalIgnoreCase))
        {
            var outcome = await _unitOfWork.ExecuteInTransactionAsync(async ct =>
            {
                var offer = await _unitOfWork.TransportOffers.GetActiveEntityForDeleteAsync(adId, ct);
                if (offer == null)
                {
                    return (Found: false, Cascade: MatchCascadeResult.Empty);
                }

                var activeMatches = await _unitOfWork.Transports.GetActiveMatchInfosForOfferAsync(offer.Id, ct);
                var cascade = await _matchLifecycleService.CancelMatchesForDeletedAdAsync(
                    activeMatches,
                    offer.UserId,
                    "Ride listing was removed by moderation.",
                    "the listing was removed by moderation.",
                    ct);

                _unitOfWork.TransportOffers.Remove(offer);
                await _unitOfWork.SaveChangesAsync(ct);
                return (Found: true, Cascade: cascade);
            }, cancellationToken);

            if (!outcome.Found)
            {
                return ServiceResult.NotFound<bool>("Ride offer listing not found.");
            }

            await _matchLifecycleService.DispatchCancellationNotificationsAsync(outcome.Cascade, cancellationToken);
            return ServiceResult.Ok(true);
        }

        return ServiceResult.BadRequest<bool>("adType must be 'Need' or 'Offer'.");
    }

    public Task<IReadOnlyList<AdminUserModel>> GetUsersAsync(
        string? search = null,
        int limit = DefaultLimit,
        CancellationToken cancellationToken = default)
    {
        var clampedLimit = limit <= 0 ? DefaultLimit : Math.Min(limit, MaxLimit);
        return _unitOfWork.Reports.GetUsersAsync(search, clampedLimit, cancellationToken);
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
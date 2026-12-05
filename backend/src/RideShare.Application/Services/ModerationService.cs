using System.Text;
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

    public ModerationService(IUnitOfWork unitOfWork)
    {
        _unitOfWork = unitOfWork;
    }

    public async Task<TransportActionResult<ReportModel>> CreateReportAsync(
        CreateReportRequest request,
        Guid reporterUserId,
        CancellationToken cancellationToken = default)
    {
        var sanitizedReason = SanitizeText(request.Reason);
        if (string.IsNullOrWhiteSpace(sanitizedReason))
        {
            return TransportActionResult.BadRequest<ReportModel>("Report reason is required.");
        }

        if (sanitizedReason.Length > CreateReportRequestValidator.MaxReasonLength)
        {
            return TransportActionResult.BadRequest<ReportModel>(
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
                    return TransportActionResult.NotFound<ReportModel>("Target ride need listing not found.");
                }

                if (need.UserId == reporterUserId)
                {
                    return TransportActionResult.BadRequest<ReportModel>("You cannot report your own listing.");
                }

                resolvedTargetUserId = need.UserId;
            }
            else if (string.Equals(request.TargetAdType, "Offer", StringComparison.OrdinalIgnoreCase))
            {
                normalizedAdType = "Offer";
                var offer = await _unitOfWork.TransportOffers.GetActiveEntityByIdAsync(request.TargetAdId.Value, cancellationToken);
                if (offer == null || !offer.IsAd)
                {
                    return TransportActionResult.NotFound<ReportModel>("Target ride offer listing not found.");
                }

                if (offer.UserId == reporterUserId)
                {
                    return TransportActionResult.BadRequest<ReportModel>("You cannot report your own listing.");
                }

                resolvedTargetUserId = offer.UserId;
            }
            else
            {
                return TransportActionResult.BadRequest<ReportModel>("TargetAdType must be 'Need' or 'Offer'.");
            }
        }
        else if (resolvedTargetUserId.HasValue)
        {
            if (resolvedTargetUserId.Value == reporterUserId)
            {
                return TransportActionResult.BadRequest<ReportModel>("You cannot report yourself.");
            }

            if (!await _unitOfWork.Reports.ActiveUserExistsAsync(resolvedTargetUserId.Value, cancellationToken))
            {
                return TransportActionResult.NotFound<ReportModel>("Target user not found.");
            }
        }

        if (resolvedTargetUserId.HasValue && resolvedTargetUserId.Value == reporterUserId)
        {
            return TransportActionResult.BadRequest<ReportModel>("You cannot report yourself.");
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
        return TransportActionResult.Ok(dto!);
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

    public async Task<TransportActionResult<ReportModel>> ResolveReportAsync(
        Guid reportId,
        ResolveReportRequest request,
        Guid adminUserId,
        CancellationToken cancellationToken = default)
    {
        var report = await _unitOfWork.Reports.GetByIdAsync(reportId, cancellationToken);
        if (report == null)
        {
            return TransportActionResult.NotFound<ReportModel>("Report not found.");
        }

        if (!Enum.TryParse<EReportStatus>(request.Status, ignoreCase: true, out var parsedStatus)
            || (parsedStatus != EReportStatus.Resolved && parsedStatus != EReportStatus.Dismissed))
        {
            return TransportActionResult.BadRequest<ReportModel>("Status must be 'Resolved' or 'Dismissed'.");
        }

        var note = SanitizeText(request.ResolutionNote);
        if (note != null && note.Length > ResolveReportRequestValidator.MaxResolutionNoteLength)
        {
            return TransportActionResult.BadRequest<ReportModel>(
                $"Resolution note cannot exceed {ResolveReportRequestValidator.MaxResolutionNoteLength} characters.");
        }

        report.Status = parsedStatus;
        report.ResolutionNote = note;
        report.ResolvedByUserId = adminUserId;
        report.ResolvedAt = DateTime.UtcNow;

        await _unitOfWork.SaveChangesAsync(cancellationToken);

        var dto = await _unitOfWork.Reports.GetDtoByIdAsync(report.Id, cancellationToken);
        return TransportActionResult.Ok(dto!);
    }

    public async Task<TransportActionResult<bool>> HideAdAsync(
        string adType,
        Guid adId,
        CancellationToken cancellationToken = default)
    {
        if (string.Equals(adType, "Need", StringComparison.OrdinalIgnoreCase))
        {
            var need = await _unitOfWork.TransportNeeds.GetActiveEntityByIdAsync(adId, cancellationToken);
            if (need == null)
            {
                return TransportActionResult.NotFound<bool>("Ride need listing not found.");
            }

            _unitOfWork.TransportNeeds.Remove(need);
            await _unitOfWork.SaveChangesAsync(cancellationToken);
            return TransportActionResult.Ok(true);
        }

        if (string.Equals(adType, "Offer", StringComparison.OrdinalIgnoreCase))
        {
            var offer = await _unitOfWork.TransportOffers.GetActiveEntityByIdAsync(adId, cancellationToken);
            if (offer == null)
            {
                return TransportActionResult.NotFound<bool>("Ride offer listing not found.");
            }

            _unitOfWork.TransportOffers.Remove(offer);
            await _unitOfWork.SaveChangesAsync(cancellationToken);
            return TransportActionResult.Ok(true);
        }

        return TransportActionResult.BadRequest<bool>("adType must be 'Need' or 'Offer'.");
    }

    public Task<IReadOnlyList<AdminUserModel>> GetUsersAsync(
        string? search = null,
        int limit = DefaultLimit,
        CancellationToken cancellationToken = default)
    {
        var clampedLimit = limit <= 0 ? DefaultLimit : Math.Min(limit, MaxLimit);
        return _unitOfWork.Reports.GetUsersAsync(search, clampedLimit, cancellationToken);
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
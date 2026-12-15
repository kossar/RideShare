using RideShare.Domain.Common;
using RideShare.Domain.Enums;
using RideShare.Domain.Identity;

namespace RideShare.Domain.Entities;

public class Report : DomainEntity
{
    public const int MaxReasonLength = 1000;
    public const int MaxDisputeReasonLength = 500;
    public const int MaxResolutionNoteLength = 500;

    public Guid ReporterId { get; private set; }
    public User? Reporter { get; private set; }
    public Guid? TargetUserId { get; private set; }
    public User? TargetUser { get; private set; }
    public Guid? TargetAdId { get; private set; }
    public EReportTargetAdType? TargetAdType { get; private set; }
    public Guid? TransportId { get; private set; }
    public Transport? Transport { get; private set; }
    public Guid? TargetReviewId { get; private set; }
    public Review? TargetReview { get; private set; }
    public EReportCategory Category { get; private set; } = EReportCategory.Other;
    public string Reason { get; private set; } = default!;
    public string? DisputeReason { get; private set; }
    public Guid? DisputedByUserId { get; private set; }
    public DateTime? DisputedAt { get; private set; }
    public EReportStatus Status { get; private set; } = EReportStatus.Open;
    public string? ResolutionNote { get; private set; }
    public Guid? ResolvedByUserId { get; private set; }
    public DateTime? ResolvedAt { get; private set; }

    private Report()
    {
    }

    public static Report CreateForUser(
        Guid reporterId,
        Guid targetUserId,
        EReportCategory category,
        string reason)
    {
        ValidateCommon(reporterId, category, reason);
        if (targetUserId == Guid.Empty)
        {
            throw new ArgumentException("TargetUserId cannot be empty.", nameof(targetUserId));
        }

        if (targetUserId == reporterId)
        {
            throw new ArgumentException("Reporter cannot report themselves.", nameof(targetUserId));
        }

        return new Report
        {
            ReporterId = reporterId,
            TargetUserId = targetUserId,
            Category = category,
            Reason = reason.Trim(),
            Status = EReportStatus.Open
        };
    }

    public static Report CreateForAd(
        Guid reporterId,
        Guid targetAdId,
        EReportTargetAdType targetAdType,
        Guid? targetUserId,
        EReportCategory category,
        string reason)
    {
        ValidateCommon(reporterId, category, reason);
        if (targetAdId == Guid.Empty)
        {
            throw new ArgumentException("TargetAdId cannot be empty.", nameof(targetAdId));
        }

        if (!Enum.IsDefined(targetAdType))
        {
            throw new ArgumentOutOfRangeException(nameof(targetAdType), targetAdType, "Unsupported target ad type.");
        }

        ValidateOptionalTargetUser(reporterId, targetUserId);

        return new Report
        {
            ReporterId = reporterId,
            TargetUserId = targetUserId,
            TargetAdId = targetAdId,
            TargetAdType = targetAdType,
            Category = category,
            Reason = reason.Trim(),
            Status = EReportStatus.Open
        };
    }

    public static Report CreateForReview(
        Guid reporterId,
        Guid targetReviewId,
        Guid targetUserId,
        EReportCategory category,
        string reason)
    {
        ValidateCommon(reporterId, category, reason);
        if (targetReviewId == Guid.Empty)
        {
            throw new ArgumentException("TargetReviewId cannot be empty.", nameof(targetReviewId));
        }

        if (targetUserId == Guid.Empty)
        {
            throw new ArgumentException("TargetUserId cannot be empty.", nameof(targetUserId));
        }

        if (targetUserId == reporterId)
        {
            throw new ArgumentException("Reporter cannot report their own review.", nameof(targetUserId));
        }

        return new Report
        {
            ReporterId = reporterId,
            TargetUserId = targetUserId,
            TargetReviewId = targetReviewId,
            Category = category,
            Reason = reason.Trim(),
            Status = EReportStatus.Open
        };
    }

    public static Report CreateForNoShow(
        Guid reporterId,
        Guid transportId,
        Guid? targetUserId,
        Guid? targetAdId,
        EReportTargetAdType? targetAdType,
        string reason)
    {
        ValidateCommon(reporterId, EReportCategory.NoShow, reason);
        if (transportId == Guid.Empty)
        {
            throw new ArgumentException("TransportId cannot be empty.", nameof(transportId));
        }

        ValidateOptionalTargetUser(reporterId, targetUserId);

        if (targetAdId.HasValue != targetAdType.HasValue)
        {
            throw new ArgumentException("TargetAdId and TargetAdType must both be provided or both be null.");
        }

        if (targetAdId.HasValue)
        {
            if (targetAdId.Value == Guid.Empty)
            {
                throw new ArgumentException("TargetAdId cannot be empty.", nameof(targetAdId));
            }

            if (!Enum.IsDefined(targetAdType!.Value))
            {
                throw new ArgumentOutOfRangeException(nameof(targetAdType), targetAdType, "Unsupported target ad type.");
            }
        }

        return new Report
        {
            ReporterId = reporterId,
            TargetUserId = targetUserId,
            TargetAdId = targetAdId,
            TargetAdType = targetAdType,
            TransportId = transportId,
            Category = EReportCategory.NoShow,
            Reason = reason.Trim(),
            Status = EReportStatus.Open
        };
    }

    public void FileNoShowDispute(Guid disputedByUserId, string reason, DateTime utcNow)
    {
        if (IsDeleted)
        {
            throw new InvalidOperationException("Cannot dispute a deleted report.");
        }

        if (Category != EReportCategory.NoShow)
        {
            throw new InvalidOperationException("Only no-show reports can be disputed.");
        }

        if (Status != EReportStatus.Open)
        {
            throw new InvalidOperationException($"Cannot dispute a report in status '{Status}'.");
        }

        if (DisputedAt.HasValue)
        {
            throw new InvalidOperationException("This no-show report has already been disputed.");
        }

        if (disputedByUserId == Guid.Empty)
        {
            throw new ArgumentException("DisputedByUserId cannot be empty.", nameof(disputedByUserId));
        }

        if (disputedByUserId == ReporterId)
        {
            throw new InvalidOperationException("The reporter cannot dispute their own no-show report.");
        }

        var normalizedReason = NormalizeRequiredText(reason, MaxDisputeReasonLength, nameof(reason));
        DisputedByUserId = disputedByUserId;
        DisputeReason = normalizedReason;
        DisputedAt = DateTime.SpecifyKind(utcNow, DateTimeKind.Utc);
    }

    public void Resolve(Guid resolvedByUserId, string? resolutionNote, DateTime utcNow) =>
        Close(EReportStatus.Resolved, resolvedByUserId, resolutionNote, utcNow);

    public void Dismiss(Guid resolvedByUserId, string? resolutionNote, DateTime utcNow) =>
        Close(EReportStatus.Dismissed, resolvedByUserId, resolutionNote, utcNow);

    private void Close(EReportStatus targetStatus, Guid resolvedByUserId, string? resolutionNote, DateTime utcNow)
    {
        if (IsDeleted)
        {
            throw new InvalidOperationException("Cannot transition a deleted report.");
        }

        if (Status != EReportStatus.Open)
        {
            throw new InvalidOperationException($"Cannot transition a report from status '{Status}' to '{targetStatus}'.");
        }

        if (resolvedByUserId == Guid.Empty)
        {
            throw new ArgumentException("ResolvedByUserId cannot be empty.", nameof(resolvedByUserId));
        }

        var normalizedNote = NormalizeOptionalText(resolutionNote, MaxResolutionNoteLength, nameof(resolutionNote));
        Status = targetStatus;
        ResolutionNote = normalizedNote;
        ResolvedByUserId = resolvedByUserId;
        ResolvedAt = DateTime.SpecifyKind(utcNow, DateTimeKind.Utc);
    }

    private static void ValidateCommon(Guid reporterId, EReportCategory category, string reason)
    {
        if (reporterId == Guid.Empty)
        {
            throw new ArgumentException("ReporterId cannot be empty.", nameof(reporterId));
        }

        if (!Enum.IsDefined(category))
        {
            throw new ArgumentOutOfRangeException(nameof(category), category, "Unsupported report category.");
        }

        _ = NormalizeRequiredText(reason, MaxReasonLength, nameof(reason));
    }

    private static void ValidateOptionalTargetUser(Guid reporterId, Guid? targetUserId)
    {
        if (!targetUserId.HasValue)
        {
            return;
        }

        if (targetUserId.Value == Guid.Empty)
        {
            throw new ArgumentException("TargetUserId cannot be empty.", nameof(targetUserId));
        }

        if (targetUserId.Value == reporterId)
        {
            throw new ArgumentException("Reporter cannot report themselves.", nameof(targetUserId));
        }
    }

    private static string NormalizeRequiredText(string value, int maxLength, string paramName)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new ArgumentException("Value cannot be null or whitespace.", paramName);
        }

        var trimmed = value.Trim();
        if (trimmed.Length > maxLength)
        {
            throw new ArgumentException($"Value cannot exceed {maxLength} characters.", paramName);
        }

        return trimmed;
    }

    private static string? NormalizeOptionalText(string? value, int maxLength, string paramName)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var trimmed = value.Trim();
        if (trimmed.Length > maxLength)
        {
            throw new ArgumentException($"Value cannot exceed {maxLength} characters.", paramName);
        }

        return trimmed;
    }
}
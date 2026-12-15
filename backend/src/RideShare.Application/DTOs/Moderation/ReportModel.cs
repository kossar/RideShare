using RideShare.Application.Common;
using RideShare.Domain.Enums;

namespace RideShare.Application.DTOs.Moderation;

public class ReportModel
{
    public Guid Id { get; set; }
    public Guid ReporterId { get; set; }
    public string ReporterName { get; set; } = default!;
    public Guid? TargetUserId { get; set; }
    public string? TargetUserName { get; set; }
    public Guid? TargetAdId { get; set; }

    [OpenApiStringEnum("Need", "Offer")]
    public string? TargetAdType { get; set; }
    public Guid? TransportId { get; set; }
    public Guid? TargetReviewId { get; set; }
    public int? TargetReviewRating { get; set; }
    public string? TargetReviewComment { get; set; }
    public bool TargetReviewIsDeleted { get; set; }

    [OpenApiStringEnum(typeof(EReportCategory))]
    public string Category { get; set; } = default!;
    public string Reason { get; set; } = default!;
    public bool IsDisputed { get; set; }
    public string? DisputeReason { get; set; }
    public DateTime? DisputedAt { get; set; }

    [OpenApiStringEnum(typeof(EReportStatus))]
    public string Status { get; set; } = default!;
    public string? ResolutionNote { get; set; }
    public DateTime? ResolvedAt { get; set; }
    public DateTime CreatedAt { get; set; }
}
using RideShare.Application.Common;
using RideShare.Domain.Enums;

namespace RideShare.Application.DTOs.Moderation;

public class CreateReportRequest
{
    public Guid? TargetUserId { get; set; }
    public Guid? TargetAdId { get; set; }

    [OpenApiStringEnum("Need", "Offer")]
    public string? TargetAdType { get; set; }
    public Guid? TargetReviewId { get; set; }

    [OpenApiStringEnum(typeof(EReportCategory))]
    public string Category { get; set; } = default!;
    public string Reason { get; set; } = default!;
}
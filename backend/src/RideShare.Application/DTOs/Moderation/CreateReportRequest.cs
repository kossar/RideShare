using RideShare.Application.Common;

namespace RideShare.Application.DTOs.Moderation;

public class CreateReportRequest
{
    public Guid? TargetUserId { get; set; }
    public Guid? TargetAdId { get; set; }

    [OpenApiStringEnum("Need", "Offer")]
    public string? TargetAdType { get; set; }
    public string Reason { get; set; } = default!;
}
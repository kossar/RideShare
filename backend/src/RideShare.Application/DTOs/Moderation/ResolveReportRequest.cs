using RideShare.Application.Common;

namespace RideShare.Application.DTOs.Moderation;

public class ResolveReportRequest
{
    [OpenApiStringEnum("Resolved", "Dismissed")]
    public string Status { get; set; } = default!;
    public string? ResolutionNote { get; set; }
}
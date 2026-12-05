namespace RideShare.Application.DTOs.Moderation;

public class ResolveReportRequest
{
    public string Status { get; set; } = default!;
    public string? ResolutionNote { get; set; }
}
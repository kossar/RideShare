using RideShare.Domain.Common;
using RideShare.Domain.Enums;
using RideShare.Domain.Identity;

namespace RideShare.Domain.Entities;

public class Report : DomainEntity
{
    public Guid ReporterId { get; set; }
    public User? Reporter { get; set; }
    public Guid? TargetUserId { get; set; }
    public User? TargetUser { get; set; }
    public Guid? TargetAdId { get; set; }
    public string? TargetAdType { get; set; }
    public Guid? TransportId { get; set; }
    public Transport? Transport { get; set; }
    public Guid? TargetReviewId { get; set; }
    public Review? TargetReview { get; set; }
    public EReportCategory Category { get; set; } = EReportCategory.Other;
    public string Reason { get; set; } = default!;
    public string? DisputeReason { get; set; }
    public Guid? DisputedByUserId { get; set; }
    public DateTime? DisputedAt { get; set; }
    public EReportStatus Status { get; set; } = EReportStatus.Open;
    public string? ResolutionNote { get; set; }
    public Guid? ResolvedByUserId { get; set; }
    public DateTime? ResolvedAt { get; set; }
}
using RideShare.Application.Common;

namespace RideShare.Application.DTOs.Transport;

public class ScheduleItemModel
{
    public Guid Id { get; set; }
    public Guid TargetAdId { get; set; }

    [OpenApiStringEnum("Need", "Offer")]
    public string TargetAdType { get; set; } = default!;

    [OpenApiStringEnum("Passenger", "Driver")]
    public string Role { get; set; } = default!;

    [OpenApiStringEnum("Open", "Submitted", "Accepted", "Denied", "Completed", "Cancelled", "NoShow", "Expired")]
    public string Status { get; set; } = default!;
    public string OriginCity { get; set; } = default!;
    public string OriginAddress { get; set; } = default!;
    public string DestinationCity { get; set; } = default!;
    public DateTime StartAt { get; set; }
    public decimal Price { get; set; }
    public int SeatCount { get; set; }
    public Guid? CounterpartUserId { get; set; }
    public string? CounterpartName { get; set; }
    public string? CancellationReason { get; set; }
    public int UnreadMessageCount { get; set; }
    public bool CanReview { get; set; }
    public bool HasReviewed { get; set; }
    public bool CanComplete { get; set; }
    public bool CanReportNoShow { get; set; }
}
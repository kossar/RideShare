using RideShare.Application.Common;

namespace RideShare.Application.DTOs.Review;

public class ReviewModel
{
    public Guid Id { get; set; }
    public Guid TransportId { get; set; }
    public Guid ReviewerId { get; set; }
    public string ReviewerName { get; set; } = default!;
    public Guid RevieweeId { get; set; }

    [OpenApiStringEnum("Driver", "Passenger")]
    public string? RevieweeRole { get; set; }
    public string? OriginCity { get; set; }
    public string? DestinationCity { get; set; }
    public int Rating { get; set; }
    public string? Comment { get; set; }
    public bool IsPublished { get; set; }
    public DateTime? PublishedAt { get; set; }
    public DateTime CreatedAt { get; set; }
}
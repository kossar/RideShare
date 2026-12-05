namespace RideShare.Application.DTOs.Review;

public class ReviewModel
{
    public Guid Id { get; set; }
    public Guid TransportId { get; set; }
    public Guid ReviewerId { get; set; }
    public string ReviewerName { get; set; } = default!;
    public Guid RevieweeId { get; set; }
    public int Rating { get; set; }
    public string? Comment { get; set; }
    public DateTime CreatedAt { get; set; }
}
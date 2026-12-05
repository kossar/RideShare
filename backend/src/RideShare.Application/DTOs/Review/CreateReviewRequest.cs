namespace RideShare.Application.DTOs.Review;

public class CreateReviewRequest
{
    public Guid TransportId { get; set; }
    public int Rating { get; set; }
    public string? Comment { get; set; }
}
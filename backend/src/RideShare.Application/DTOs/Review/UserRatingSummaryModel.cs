namespace RideShare.Application.DTOs.Review;

public class UserRatingSummaryModel
{
    public double? AverageRating { get; set; }
    public int ReviewCount { get; set; }
    public bool EmailConfirmed { get; set; }
    public IReadOnlyList<ReviewModel> RecentReviews { get; set; } = Array.Empty<ReviewModel>();
}
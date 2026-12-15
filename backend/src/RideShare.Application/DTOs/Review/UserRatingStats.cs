namespace RideShare.Application.DTOs.Review;

public sealed record UserRatingStats(
    double? AverageRating,
    int ReviewCount,
    double? DriverAverageRating,
    int DriverReviewCount,
    double? PassengerAverageRating,
    int PassengerReviewCount)
{
    public static readonly UserRatingStats Empty = new(null, 0, null, 0, null, 0);

    public int GetReviewCountForRole(ReviewRoleFilter? role) =>
        role switch
        {
            ReviewRoleFilter.Driver => DriverReviewCount,
            ReviewRoleFilter.Passenger => PassengerReviewCount,
            _ => ReviewCount
        };
}
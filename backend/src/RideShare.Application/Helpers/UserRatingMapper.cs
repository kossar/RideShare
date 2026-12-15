using RideShare.Application.DTOs.Ad;
using RideShare.Application.DTOs.Identity;
using RideShare.Application.DTOs.Review;

namespace RideShare.Application.Helpers;

public static class UserRatingMapper
{
    public static void Apply(PublicUserProfileModel target, UserRatingStats stats)
    {
        target.AverageRating = stats.AverageRating;
        target.ReviewCount = stats.ReviewCount;
        target.DriverAverageRating = stats.DriverAverageRating;
        target.DriverReviewCount = stats.DriverReviewCount;
        target.PassengerAverageRating = stats.PassengerAverageRating;
        target.PassengerReviewCount = stats.PassengerReviewCount;
    }

    public static void Apply(UserRatingSummaryModel target, UserRatingStats stats)
    {
        target.AverageRating = stats.AverageRating;
        target.ReviewCount = stats.ReviewCount;
        target.DriverAverageRating = stats.DriverAverageRating;
        target.DriverReviewCount = stats.DriverReviewCount;
        target.PassengerAverageRating = stats.PassengerAverageRating;
        target.PassengerReviewCount = stats.PassengerReviewCount;
    }

    public static void Apply(PosterContactModel target, UserRatingStats stats)
    {
        target.AverageRating = stats.AverageRating;
        target.ReviewCount = stats.ReviewCount;
        target.DriverAverageRating = stats.DriverAverageRating;
        target.DriverReviewCount = stats.DriverReviewCount;
        target.PassengerAverageRating = stats.PassengerAverageRating;
        target.PassengerReviewCount = stats.PassengerReviewCount;
    }

    public static void Apply(TransportAdListModel target, UserRatingStats stats)
    {
        target.PosterAverageRating = stats.AverageRating;
        target.PosterReviewCount = stats.ReviewCount;
        target.DriverAverageRating = stats.DriverAverageRating;
        target.DriverReviewCount = stats.DriverReviewCount;
        target.PassengerAverageRating = stats.PassengerAverageRating;
        target.PassengerReviewCount = stats.PassengerReviewCount;
    }
}
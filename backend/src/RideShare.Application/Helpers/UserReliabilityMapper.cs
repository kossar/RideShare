using RideShare.Application.DTOs.Ad;
using RideShare.Application.DTOs.Identity;

namespace RideShare.Application.Helpers;

public static class UserReliabilityMapper
{
    public static void Apply(PublicUserProfileModel target, UserReliabilityMetrics metrics)
    {
        target.DriverCompletedRidesCount = metrics.DriverCompletedRidesCount;
        target.PassengerCompletedRidesCount = metrics.PassengerCompletedRidesCount;
        target.AcceptedCancellationCount = metrics.AcceptedCancellationCount;
        target.LateCancellationCount = metrics.LateCancellationCount;
        target.ReliableCompletionRatePercent = metrics.ReliableCompletionRatePercent;
        target.MedianResponseMinutes = metrics.MedianResponseMinutes;
    }

    public static void Apply(PosterContactModel target, UserReliabilityMetrics metrics)
    {
        target.DriverCompletedRidesCount = metrics.DriverCompletedRidesCount;
        target.PassengerCompletedRidesCount = metrics.PassengerCompletedRidesCount;
        target.AcceptedCancellationCount = metrics.AcceptedCancellationCount;
        target.LateCancellationCount = metrics.LateCancellationCount;
        target.ReliableCompletionRatePercent = metrics.ReliableCompletionRatePercent;
        target.MedianResponseMinutes = metrics.MedianResponseMinutes;
    }

    public static void Apply(TransportAdListModel target, UserReliabilityMetrics metrics)
    {
        target.DriverCompletedRidesCount = metrics.DriverCompletedRidesCount;
        target.PassengerCompletedRidesCount = metrics.PassengerCompletedRidesCount;
        target.AcceptedCancellationCount = metrics.AcceptedCancellationCount;
        target.LateCancellationCount = metrics.LateCancellationCount;
        target.ReliableCompletionRatePercent = metrics.ReliableCompletionRatePercent;
        target.MedianResponseMinutes = metrics.MedianResponseMinutes;
    }
}
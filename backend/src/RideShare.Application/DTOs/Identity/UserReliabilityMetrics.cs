namespace RideShare.Application.DTOs.Identity;

public sealed record UserReliabilityMetrics(
    int DriverCompletedRidesCount,
    int PassengerCompletedRidesCount,
    int AcceptedCancellationCount,
    int LateCancellationCount,
    double? ReliableCompletionRatePercent,
    int? MedianResponseMinutes)
{
    public static readonly UserReliabilityMetrics Empty = new(0, 0, 0, 0, null, null);
}
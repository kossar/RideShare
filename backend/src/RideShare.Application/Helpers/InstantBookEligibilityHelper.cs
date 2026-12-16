using RideShare.Application.Interfaces;

namespace RideShare.Application.Helpers;

/// <summary>
/// Evaluates whether a passenger's account meets a ride offer's Instant Book guardrails.
/// </summary>
public static class InstantBookEligibilityHelper
{
    public const string EmailNotVerifiedReason = "EmailNotVerified";
    public const string MinRatingNotMetReason = "MinRatingNotMet";
    public const string EmailNotVerifiedAndMinRatingNotMetReason = "EmailNotVerifiedAndMinRatingNotMet";
    public const string ReliabilityGuardrailNotMetReason = "ReliabilityGuardrailNotMet";
    public static readonly TimeSpan ReliabilityWindow = TimeSpan.FromDays(90);
    public const int ConfirmedNoShowThreshold = 1;
    public const int LateCancellationThreshold = 2;

    /// <summary>
    /// Evaluates verified-email and minimum-rating Instant Book guardrails for a viewer.
    /// </summary>
    public static Task<(bool IsEligible, string? IneligibleReason)> EvaluateViewerEligibilityAsync(
        IUnitOfWork unitOfWork,
        Guid viewerUserId,
        bool instantBookVerifiedOnly,
        decimal? instantBookMinRating,
        CancellationToken cancellationToken = default) =>
        EvaluateViewerEligibilityAsync(
            unitOfWork,
            viewerUserId,
            instantBookVerifiedOnly,
            instantBookMinRating,
            instantBookExcludeRecentNoShows: false,
            utcNow: DateTime.MinValue,
            cancellationToken);

    /// <summary>
    /// Evaluates verified-email, minimum-rating, and recent reliability Instant Book guardrails for a viewer.
    /// </summary>
    public static async Task<(bool IsEligible, string? IneligibleReason)> EvaluateViewerEligibilityAsync(
        IUnitOfWork unitOfWork,
        Guid viewerUserId,
        bool instantBookVerifiedOnly,
        decimal? instantBookMinRating,
        bool instantBookExcludeRecentNoShows,
        DateTime utcNow,
        CancellationToken cancellationToken = default)
    {
        var emailVerifiedOk = true;
        if (instantBookVerifiedOnly)
        {
            var passengerInfo = await unitOfWork.Users.GetPublicProfileInfoAsync(viewerUserId, cancellationToken);
            emailVerifiedOk = passengerInfo != null && passengerInfo.EmailConfirmed;
        }

        var minRatingOk = true;
        if (instantBookMinRating.HasValue)
        {
            var (averageRating, reviewCount) = await unitOfWork.Reviews.GetRatingStatsForUserAsync(viewerUserId, cancellationToken);
            minRatingOk = reviewCount > 0
                && averageRating.HasValue
                && (decimal)averageRating.Value >= instantBookMinRating.Value;
        }

        if (!emailVerifiedOk || !minRatingOk)
        {
            var reason = (!emailVerifiedOk, !minRatingOk) switch
            {
                (true, true) => EmailNotVerifiedAndMinRatingNotMetReason,
                (true, false) => EmailNotVerifiedReason,
                (false, true) => MinRatingNotMetReason,
                _ => null
            };

            return (false, reason);
        }

        if (instantBookExcludeRecentNoShows)
        {
            var windowStartUtc = utcNow - ReliabilityWindow;
            var confirmedNoShowCount = await unitOfWork.Transports.GetConfirmedNoShowCountInWindowAsync(
                viewerUserId,
                windowStartUtc,
                cancellationToken);
            if (confirmedNoShowCount >= ConfirmedNoShowThreshold)
            {
                return (false, ReliabilityGuardrailNotMetReason);
            }

            var lateCancellationCount = await unitOfWork.Transports.GetLateCancellationCountInWindowAsync(
                viewerUserId,
                windowStartUtc,
                cancellationToken);
            if (lateCancellationCount >= LateCancellationThreshold)
            {
                return (false, ReliabilityGuardrailNotMetReason);
            }
        }

        return (true, null);
    }
}
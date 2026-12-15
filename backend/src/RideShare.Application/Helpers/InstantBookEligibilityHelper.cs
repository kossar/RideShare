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

    /// <summary>
    /// Evaluates verified-email and minimum-rating Instant Book guardrails for a viewer.
    /// </summary>
    public static async Task<(bool IsEligible, string? IneligibleReason)> EvaluateViewerEligibilityAsync(
        IUnitOfWork unitOfWork,
        Guid viewerUserId,
        bool instantBookVerifiedOnly,
        decimal? instantBookMinRating,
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

        return (true, null);
    }
}
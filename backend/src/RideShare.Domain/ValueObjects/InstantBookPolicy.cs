namespace RideShare.Domain.ValueObjects;

/// <summary>
/// Immutable Instant Book guardrail configuration ensuring restriction flags only exist when Instant Book is enabled.
/// </summary>
public sealed record InstantBookPolicy
{
    public const decimal MinAllowedRating = 1.0m;
    public const decimal MaxAllowedRating = 5.0m;

    public static readonly InstantBookPolicy Disabled = new(false, false, false, null);

    public bool Enabled { get; }
    public bool VerifiedOnly { get; }
    public bool ExcludeRecentNoShows { get; }
    public decimal? MinRating { get; }

    private InstantBookPolicy(
        bool enabled,
        bool verifiedOnly,
        bool excludeRecentNoShows,
        decimal? minRating)
    {
        Enabled = enabled;
        VerifiedOnly = verifiedOnly;
        ExcludeRecentNoShows = excludeRecentNoShows;
        MinRating = minRating;
    }

    public static InstantBookPolicy Create(
        bool enabled,
        bool verifiedOnly = false,
        bool excludeRecentNoShows = false,
        decimal? minRating = null)
    {
        if (!enabled)
        {
            return Disabled;
        }

        if (minRating.HasValue && (minRating.Value < MinAllowedRating || minRating.Value > MaxAllowedRating))
        {
            throw new ArgumentOutOfRangeException(
                nameof(minRating),
                minRating,
                $"InstantBookMinRating must be between {MinAllowedRating:0.0} and {MaxAllowedRating:0.0}.");
        }

        return new InstantBookPolicy(
            enabled: true,
            verifiedOnly: verifiedOnly,
            excludeRecentNoShows: excludeRecentNoShows,
            minRating: minRating);
    }

    public static InstantBookPolicy FromPersisted(
        bool enabled,
        bool verifiedOnly,
        bool excludeRecentNoShows,
        decimal? minRating)
    {
        if (!enabled)
        {
            return Disabled;
        }

        var normalizedRating = minRating.HasValue && minRating.Value >= MinAllowedRating && minRating.Value <= MaxAllowedRating
            ? minRating
            : null;
        return new InstantBookPolicy(true, verifiedOnly, excludeRecentNoShows, normalizedRating);
    }
}
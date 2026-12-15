namespace RideShare.Application.Common;

public sealed class JwtOptions
{
    public const string SectionName = "JWT";
    public const double DefaultAccessTokenExpireMinutes = 15;
    public const double DefaultRefreshTokenExpireDays = 90;
    public const double DefaultRefreshGraceWindowSeconds = 30;

    public string Key { get; set; } = string.Empty;
    public string Issuer { get; set; } = string.Empty;
    public string? Audience { get; set; }
    public double? AccessTokenExpireMinutes { get; set; }
    public double? ExpireDays { get; set; }
    public double? RefreshTokenExpireDays { get; set; }
    public double? RefreshGraceWindowSeconds { get; set; }

    public double ResolveAccessTokenExpireMinutes()
    {
        if (AccessTokenExpireMinutes.HasValue && AccessTokenExpireMinutes.Value > 0)
        {
            return AccessTokenExpireMinutes.Value;
        }

        if (ExpireDays.HasValue && ExpireDays.Value > 0)
        {
            return ExpireDays.Value * 24 * 60;
        }

        return DefaultAccessTokenExpireMinutes;
    }

    public double ResolveRefreshTokenExpireDays() =>
        RefreshTokenExpireDays.HasValue && RefreshTokenExpireDays.Value > 0
            ? RefreshTokenExpireDays.Value
            : DefaultRefreshTokenExpireDays;

    public TimeSpan ResolveRefreshGraceWindow()
    {
        var resolvedSeconds = RefreshGraceWindowSeconds.HasValue
            ? Math.Max(0, RefreshGraceWindowSeconds.Value)
            : DefaultRefreshGraceWindowSeconds;
        return TimeSpan.FromSeconds(resolvedSeconds);
    }

    /// <summary>
    /// Resolves the JWT audience, falling back to <see cref="Issuer"/> when <see cref="Audience"/> is blank.
    /// </summary>
    public string ResolveAudience() => ResolveAudience(Issuer, Audience);

    /// <summary>
    /// Resolves the JWT audience from explicit issuer/audience values, falling back to <paramref name="issuer"/> when <paramref name="audience"/> is blank.
    /// </summary>
    public static string ResolveAudience(string issuer, string? audience) =>
        string.IsNullOrWhiteSpace(audience) ? issuer : audience;
}
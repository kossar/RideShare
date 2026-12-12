namespace RideShare.Application.Helpers;

public static class NoShowPolicyHelper
{
    public static readonly TimeSpan DisputeWindow = TimeSpan.FromHours(48);
    public static readonly TimeSpan RollingWindow = TimeSpan.FromDays(30);
    public static readonly TimeSpan CooldownDuration = TimeSpan.FromDays(7);
    public const int CooldownThreshold = 2;

    public static bool IsCooldownActive(DateTime? cooldownUntilUtc, DateTime utcNow) =>
        cooldownUntilUtc.HasValue && cooldownUntilUtc.Value > utcNow;

    public static string FormatCooldownRestrictionMessage(DateTime cooldownUntilUtc) =>
        $"Your account is temporarily restricted from creating new ride offers or seat requests due to repeated no-shows until {cooldownUntilUtc:yyyy-MM-dd HH:mm} UTC.";
}
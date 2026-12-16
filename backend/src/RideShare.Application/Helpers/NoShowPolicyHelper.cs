using RideShare.Application.Common;
using RideShare.Application.Interfaces;

namespace RideShare.Application.Helpers;

public static class NoShowPolicyHelper
{
    public static readonly TimeSpan DisputeWindow = TimeSpan.FromHours(48);
    public static readonly TimeSpan RollingWindow = TimeSpan.FromDays(30);
    public static readonly TimeSpan CooldownDuration = TimeSpan.FromDays(7);
    public const int CooldownThreshold = 2;
    public const int LateCancellationCooldownThreshold = 3;

    public static bool IsCooldownActive(DateTime? cooldownUntilUtc, DateTime utcNow) =>
        cooldownUntilUtc.HasValue && cooldownUntilUtc.Value > utcNow;

    public static string FormatCooldownRestrictionMessage(DateTime cooldownUntilUtc) =>
        $"Your account is temporarily restricted from creating new ride offers or seat requests due to repeated no-shows or late cancellations until {cooldownUntilUtc:yyyy-MM-dd HH:mm} UTC.";

    public static async Task<NotificationTemplate?> ApplyCooldownAsync(
        IUserRepository users,
        Guid userId,
        DateTime utcNow,
        NotificationContentKey warningKey,
        CancellationToken cancellationToken = default)
    {
        var existingCooldown = await users.GetNoShowCooldownUntilAsync(userId, cancellationToken);
        var candidateCooldown = utcNow + CooldownDuration;
        var cooldownUntil = existingCooldown.HasValue && existingCooldown.Value > candidateCooldown
            ? existingCooldown.Value
            : candidateCooldown;
        await users.SetNoShowCooldownUntilAsync(userId, cooldownUntil, cancellationToken);

        if (IsCooldownActive(existingCooldown, utcNow))
        {
            return null;
        }

        return new NotificationTemplate(
            warningKey,
            new Dictionary<string, string>
            {
                ["untilUtc"] = $"{cooldownUntil:yyyy-MM-dd HH:mm} UTC"
            });
    }

    /// <summary>
    /// Clears a user's cooldown only when both rolling confirmed no-shows and rolling
    /// late cancellations are below their respective thresholds.
    /// </summary>
    public static async Task ClearCooldownIfBelowThresholdsAsync(
        ITransportRepository transports,
        IUserRepository users,
        Guid userId,
        DateTime utcNow,
        CancellationToken cancellationToken = default)
    {
        var windowStartUtc = utcNow - RollingWindow;
        var confirmedNoShowCount = await transports.GetConfirmedNoShowCountInWindowAsync(
            userId,
            windowStartUtc,
            cancellationToken);
        if (confirmedNoShowCount >= CooldownThreshold)
        {
            return;
        }

        var lateCancellationCount = await transports.GetLateCancellationCountInWindowAsync(
            userId,
            windowStartUtc,
            cancellationToken);
        if (lateCancellationCount >= LateCancellationCooldownThreshold)
        {
            return;
        }

        await users.SetNoShowCooldownUntilAsync(userId, null, cancellationToken);
    }
}
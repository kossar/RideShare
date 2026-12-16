using RideShare.Domain.Enums;

namespace RideShare.Domain.ValueObjects;

/// <summary>
/// Immutable ride-day participant check-in snapshot enforcing valid status/delay coupling and window invariants.
/// </summary>
public sealed record RideCheckIn
{
    public const int MinDelayMinutes = 5;
    public const int MaxDelayMinutes = 60;
    public static readonly TimeSpan ConfirmationBeforeDepartureWindow = TimeSpan.FromHours(24);
    public static readonly TimeSpan BeforeDepartureWindow = TimeSpan.FromHours(2);
    public static readonly TimeSpan AfterDepartureGraceWindow = TimeSpan.FromHours(6);

    public static readonly RideCheckIn None = new(ECheckInStatus.None, null, null);

    public ECheckInStatus Status { get; }
    public int? DelayMinutes { get; }
    public DateTime? UpdatedAtUtc { get; }

    private RideCheckIn(ECheckInStatus status, int? delayMinutes, DateTime? updatedAtUtc)
    {
        Status = status;
        DelayMinutes = delayMinutes;
        UpdatedAtUtc = updatedAtUtc;
    }

    public static RideCheckIn Create(ECheckInStatus status, int? delayMinutes, DateTime utcNow)
    {
        if (!Enum.IsDefined(status))
        {
            throw new ArgumentOutOfRangeException(nameof(status), status, "Unsupported check-in status.");
        }

        if (status == ECheckInStatus.None)
        {
            if (delayMinutes.HasValue)
            {
                throw new ArgumentException("DelayMinutes cannot be specified when status is None.", nameof(delayMinutes));
            }

            return None;
        }

        if (status != ECheckInStatus.RunningLate && delayMinutes.HasValue)
        {
            throw new ArgumentException("DelayMinutes can only be specified when status is RunningLate.", nameof(delayMinutes));
        }

        if (status == ECheckInStatus.RunningLate
            && delayMinutes.HasValue
            && (delayMinutes.Value < MinDelayMinutes || delayMinutes.Value > MaxDelayMinutes))
        {
            throw new ArgumentOutOfRangeException(
                nameof(delayMinutes),
                delayMinutes,
                $"DelayMinutes must be between {MinDelayMinutes} and {MaxDelayMinutes}.");
        }

        var normalizedUtc = DateTime.SpecifyKind(utcNow, DateTimeKind.Utc);
        return new RideCheckIn(status, delayMinutes, normalizedUtc);
    }

    public static RideCheckIn FromPersisted(ECheckInStatus status, int? delayMinutes, DateTime? updatedAtUtc)
    {
        if (status == ECheckInStatus.None)
        {
            return None;
        }

        var normalizedDelay = status == ECheckInStatus.RunningLate ? delayMinutes : null;
        var normalizedUpdatedAt = updatedAtUtc.HasValue
            ? DateTime.SpecifyKind(updatedAtUtc.Value, DateTimeKind.Utc)
            : (DateTime?)null;

        return new RideCheckIn(status, normalizedDelay, normalizedUpdatedAt);
    }

    public static bool IsWithinWindow(DateTime startAtUtc, DateTime utcNow)
    {
        var normalizedStart = DateTime.SpecifyKind(startAtUtc, DateTimeKind.Utc);
        var normalizedNow = DateTime.SpecifyKind(utcNow, DateTimeKind.Utc);
        return normalizedNow >= normalizedStart - BeforeDepartureWindow
               && normalizedNow <= normalizedStart + AfterDepartureGraceWindow;
    }

    public static bool IsWithinConfirmationWindow(DateTime startAtUtc, DateTime utcNow)
    {
        var normalizedStart = DateTime.SpecifyKind(startAtUtc, DateTimeKind.Utc);
        var normalizedNow = DateTime.SpecifyKind(utcNow, DateTimeKind.Utc);
        return normalizedNow >= normalizedStart - ConfirmationBeforeDepartureWindow
               && normalizedNow <= normalizedStart + AfterDepartureGraceWindow;
    }

    public static bool IsWithinWindowForStatus(ECheckInStatus status, DateTime startAtUtc, DateTime utcNow) =>
        status switch
        {
            ECheckInStatus.Confirmed => IsWithinConfirmationWindow(startAtUtc, utcNow),
            ECheckInStatus.OnTheWay or ECheckInStatus.ArrivedAtPickup or ECheckInStatus.RunningLate =>
                IsWithinWindow(startAtUtc, utcNow),
            _ => false
        };
}
using FluentValidation;
using RideShare.Application.DTOs.Transport;
using RideShare.Domain.Enums;
using RideShare.Domain.ValueObjects;

namespace RideShare.Application.Validators;

public class CheckInTransportRequestValidator : AbstractValidator<CheckInTransportRequest>
{
    public CheckInTransportRequestValidator()
    {
        RuleFor(x => x.Status)
            .NotEmpty()
            .WithMessage("Status is required.")
            .Must(IsAllowedActionStatus)
            .WithMessage("Status must be 'Confirmed', 'OnTheWay', 'ArrivedAtPickup', or 'RunningLate'.");

        RuleFor(x => x.DelayMinutes)
            .Must((req, delay) => !delay.HasValue || TryParseActionStatus(req.Status, out var status) && status == ECheckInStatus.RunningLate)
            .WithMessage("DelayMinutes can only be provided when Status is 'RunningLate'.")
            .Must(delay => !delay.HasValue || (delay.Value >= RideCheckIn.MinDelayMinutes && delay.Value <= RideCheckIn.MaxDelayMinutes))
            .WithMessage($"DelayMinutes must be between {RideCheckIn.MinDelayMinutes} and {RideCheckIn.MaxDelayMinutes}.");
    }

    public static bool TryParseActionStatus(string? raw, out ECheckInStatus parsed)
    {
        parsed = ECheckInStatus.None;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        var trimmed = raw.Trim();
        if (int.TryParse(trimmed, out _))
        {
            return false;
        }

        return Enum.TryParse(trimmed, ignoreCase: true, out parsed)
               && parsed is ECheckInStatus.Confirmed
                   or ECheckInStatus.OnTheWay
                   or ECheckInStatus.ArrivedAtPickup
                   or ECheckInStatus.RunningLate;
    }

    private static bool IsAllowedActionStatus(string? raw) => TryParseActionStatus(raw, out _);
}
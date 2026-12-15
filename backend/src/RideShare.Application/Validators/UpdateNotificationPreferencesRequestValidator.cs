using FluentValidation;
using RideShare.Application.Common;
using RideShare.Application.DTOs.Notification;
using RideShare.Domain.Enums;

namespace RideShare.Application.Validators;

public class UpdateNotificationPreferencesRequestValidator : AbstractValidator<UpdateNotificationPreferencesRequest>
{
    public UpdateNotificationPreferencesRequestValidator()
    {
        RuleFor(x => x.Preferences)
            .NotNull()
            .WithMessage("Preferences list is required.")
            .NotEmpty()
            .WithMessage("At least one notification preference must be provided.")
            .Must(items => items == null || items.Count <= 50)
            .WithMessage("Too many notification preference items.")
            .Must(HaveUniqueTypes)
            .When(x => x.Preferences != null)
            .WithMessage("Duplicate notification types are not allowed.");

        RuleForEach(x => x.Preferences)
            .SetValidator(new NotificationPreferenceItemRequestValidator());

        When(x => x.DepartureReminderMinutes != null, () =>
        {
            RuleFor(x => x.DepartureReminderMinutes!)
                .Must(items => items.Count <= DepartureReminderSchedule.MaxLeadTimesCount)
                .WithMessage($"At most {DepartureReminderSchedule.MaxLeadTimesCount} pre-departure reminder times are allowed.")
                .Must(HaveUniqueMinutes)
                .WithMessage("Duplicate pre-departure reminder times are not allowed.");

            RuleForEach(x => x.DepartureReminderMinutes!)
                .InclusiveBetween(DepartureReminderSchedule.MinLeadMinutes, DepartureReminderSchedule.MaxLeadMinutes)
                .WithMessage(
                    $"Each pre-departure reminder lead time must be between {DepartureReminderSchedule.MinLeadMinutes} and {DepartureReminderSchedule.MaxLeadMinutes} minutes.");
        });
    }

    private static bool HaveUniqueMinutes(IReadOnlyList<int> items) =>
        items.Distinct().Count() == items.Count;

    private static bool HaveUniqueTypes(IReadOnlyList<NotificationPreferenceItemRequest> items)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in items)
        {
            if (item == null || string.IsNullOrWhiteSpace(item.Type))
            {
                continue;
            }

            if (!seen.Add(item.Type.Trim()))
            {
                return false;
            }
        }

        return true;
    }
}

public class NotificationPreferenceItemRequestValidator : AbstractValidator<NotificationPreferenceItemRequest>
{
    public NotificationPreferenceItemRequestValidator()
    {
        RuleFor(x => x.Type)
            .NotEmpty()
            .WithMessage("Notification type is required.")
            .Must(IsValidNotificationType)
            .WithMessage("Invalid notification type.");
    }

    private static bool IsValidNotificationType(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        var trimmed = raw.Trim();
        return !int.TryParse(trimmed, out _)
               && Enum.TryParse<ENotificationType>(trimmed, ignoreCase: true, out var parsed)
               && Enum.IsDefined(parsed);
    }
}
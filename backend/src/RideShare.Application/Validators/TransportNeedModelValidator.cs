using FluentValidation;
using RideShare.Application.Common;
using RideShare.Application.DTOs.TransportNeed;
using RideShare.Application.Helpers;

namespace RideShare.Application.Validators;

public abstract class TransportNeedRequestValidatorBase<T> : AbstractValidator<T> where T : ITransportNeedRequest
{
    protected TransportNeedRequestValidatorBase()
    {
        RuleFor(x => x.StartLocation)
            .NotNull()
            .When(x => !x.StartLocationId.HasValue);

        RuleFor(x => x.StartLocation!)
            .SetValidator(new CreateUpdateLocationModelValidator())
            .When(x => x.StartLocation != null);

        RuleFor(x => x.DestinationLocation)
            .NotNull()
            .When(x => !x.DestinationLocationId.HasValue);

        RuleFor(x => x.DestinationLocation!)
            .SetValidator(new CreateUpdateLocationModelValidator())
            .When(x => x.DestinationLocation != null);

        RuleFor(x => x)
            .Must(x => EntityComparisonHelper.HaveDistinctRequestLocations(
                x.StartLocationId,
                x.DestinationLocationId,
                x.StartLocation,
                x.DestinationLocation))
            .WithMessage("Start location and destination location cannot be identical.");

        RuleFor(x => x.PersonCount)
            .GreaterThan(0)
            .LessThanOrEqualTo(50);

        RuleFor(x => x.Price)
            .GreaterThanOrEqualTo(0)
            .LessThanOrEqualTo(9_999_999.99m);

        RuleFor(x => x.Description)
            .MaximumLength(512)
            .When(x => x.Description != null);

        RuleFor(x => x.StartAt)
            .Must(ApiDateInput.IsValidUtcInstant)
            .WithMessage("StartAt must be a valid timestamp with an explicit UTC offset (e.g. 'Z' or '+02:00').");

        RuleFor(x => x.LuggageSize)
            .Must(RidePreferenceHelper.IsValidLuggageSize)
            .WithMessage("LuggageSize must be one of: None, Small, Medium, Large.")
            .When(x => !string.IsNullOrWhiteSpace(x.LuggageSize));
    }
}

public class CreateUpdateTransportNeedModelValidator : TransportNeedRequestValidatorBase<CreateUpdateTransportNeedModel>
{
    public const int MaxAdditionalRecurrenceDates = 11;

    public CreateUpdateTransportNeedModelValidator()
    {
        RuleFor(x => x.RecurrenceDates)
            .Must(dates => dates!.Count <= MaxAdditionalRecurrenceDates)
            .WithMessage($"At most {MaxAdditionalRecurrenceDates + 1} total occurrences are allowed.")
            .ForEach(d => d
                .Must(ApiDateInput.IsValidUtcInstant)
                .WithMessage("Each recurrence date must be a valid timestamp with an explicit UTC offset (e.g. 'Z' or '+02:00')."))
            .When(x => x.RecurrenceDates != null);

        RuleFor(x => x.ScheduleName)
            .MaximumLength(128)
            .When(x => x.ScheduleName != null);
    }
}

public class UpdateTransportNeedRequestValidator : TransportNeedRequestValidatorBase<UpdateTransportNeedRequest>;
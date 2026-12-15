using FluentValidation;
using RideShare.Application.Common;
using RideShare.Application.DTOs.TransportOffer;
using RideShare.Application.Helpers;
using RideShare.Domain.Entities;

namespace RideShare.Application.Validators;

public abstract class TransportOfferRequestValidatorBase<T> : AbstractValidator<T> where T : ITransportOfferRequest
{
    public const int MaxStopLocations = 10;

    protected TransportOfferRequestValidatorBase()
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

        RuleFor(x => x.StopLocations)
            .Must(stops => stops!.Count <= MaxStopLocations)
            .WithMessage($"At most {MaxStopLocations} intermediate stop locations are allowed.")
            .When(x => x.StopLocations != null);

        RuleForEach(x => x.StopLocations!)
            .SetValidator(new StopLocationModelValidator())
            .When(x => x.StopLocations != null);

        RuleFor(x => x)
            .Must(x => HaveValidStopPrices(x.StopLocations, x.Price))
            .WithMessage("Stop PriceFromStart values must not exceed the offer price and must be non-decreasing along the route.")
            .When(x => x.StopLocations != null && x.StopLocations.Count > 0);

        RuleFor(x => x.Vehicle)
            .NotNull()
            .When(x => !x.VehicleId.HasValue);

        RuleFor(x => x.Vehicle!)
            .SetValidator(new CreateUpdateVehicleModelValidator())
            .When(x => x.Vehicle != null);

        RuleFor(x => x.AvailableSeatCount)
            .GreaterThan(0)
            .LessThanOrEqualTo(50);

        RuleFor(x => x.Price)
            .GreaterThanOrEqualTo(0)
            .LessThanOrEqualTo(9_999_999.99m);

        RuleForEach(x => x.AcceptedPaymentMethods)
            .Must(PaymentMethodHelper.IsValidPaymentMethod)
            .WithMessage("AcceptedPaymentMethods entries must be one of: Cash, BankTransfer.")
            .When(x => x.AcceptedPaymentMethods != null);

        RuleFor(x => x.AcceptedPaymentMethods)
            .Must(methods => methods != null && methods.Any(PaymentMethodHelper.IsValidPaymentMethod))
            .WithMessage("At least one accepted payment method (Cash or BankTransfer) is required when price is greater than 0.")
            .When(x => x.Price > 0);

        RuleFor(x => x.PaymentInstructions)
            .MaximumLength(TransportOffer.MaxPaymentInstructionsLength)
            .When(x => x.PaymentInstructions != null);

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

        RuleFor(x => x.InstantBookMinRating)
            .InclusiveBetween(1.0m, 5.0m)
            .WithMessage("InstantBookMinRating must be between 1.0 and 5.0.")
            .When(x => x.InstantBookMinRating.HasValue);
    }

    private static bool HaveValidStopPrices(List<StopLocationModel>? stops, decimal totalOfferPrice)
    {
        if (stops == null || stops.Count == 0)
        {
            return true;
        }

        decimal? prev = null;
        foreach (var stop in stops.OrderBy(s => s.OrderIndex))
        {
            if (!stop.PriceFromStart.HasValue)
            {
                continue;
            }

            if (stop.PriceFromStart.Value < 0 || stop.PriceFromStart.Value > totalOfferPrice)
            {
                return false;
            }

            if (prev.HasValue && stop.PriceFromStart.Value < prev.Value)
            {
                return false;
            }

            prev = stop.PriceFromStart.Value;
        }

        return true;
    }
}

public class CreateUpdateTransportOfferModelValidator : TransportOfferRequestValidatorBase<CreateUpdateTransportOfferModel>
{
    public const int MaxAdditionalRecurrenceDates = 11;

    public CreateUpdateTransportOfferModelValidator()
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

public class UpdateTransportOfferRequestValidator : TransportOfferRequestValidatorBase<UpdateTransportOfferRequest>;

public class StopLocationModelValidator : AbstractValidator<StopLocationModel>
{
    public const int MaxEstimatedOffsetMinutes = 10080;

    public StopLocationModelValidator()
    {
        RuleFor(x => x.OrderIndex)
            .GreaterThanOrEqualTo(0);

        RuleFor(x => x.City)
            .NotEmpty()
            .MaximumLength(128);

        RuleFor(x => x.Address)
            .MaximumLength(256)
            .When(x => x.Address != null);

        RuleFor(x => x.EstimatedOffsetMinutes)
            .InclusiveBetween(0, MaxEstimatedOffsetMinutes)
            .When(x => x.EstimatedOffsetMinutes.HasValue);

        RuleFor(x => x.Latitude)
            .Must(v => double.IsFinite(v!.Value))
            .WithMessage("Latitude must be a finite number.")
            .InclusiveBetween(-90.0, 90.0)
            .When(x => x.Latitude.HasValue);

        RuleFor(x => x.Longitude)
            .Must(v => double.IsFinite(v!.Value))
            .WithMessage("Longitude must be a finite number.")
            .InclusiveBetween(-180.0, 180.0)
            .When(x => x.Longitude.HasValue);

        RuleFor(x => x)
            .Must(x => x.Latitude.HasValue == x.Longitude.HasValue)
            .WithMessage("Latitude and Longitude must both be provided or both be omitted.");

        RuleFor(x => x.PriceFromStart)
            .GreaterThanOrEqualTo(0)
            .LessThanOrEqualTo(9_999_999.99m)
            .When(x => x.PriceFromStart.HasValue);
    }
}
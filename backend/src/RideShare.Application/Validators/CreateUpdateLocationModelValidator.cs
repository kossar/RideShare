using FluentValidation;
using RideShare.Application.DTOs.Location;

namespace RideShare.Application.Validators;

public class CreateUpdateLocationModelValidator : AbstractValidator<CreateUpdateLocationModel>
{
    public CreateUpdateLocationModelValidator()
    {
        RuleFor(x => x.Country)
            .NotEmpty()
            .MaximumLength(128);

        RuleFor(x => x.Province)
            .MaximumLength(128)
            .When(x => x.Province != null);

        RuleFor(x => x.City)
            .NotEmpty()
            .MaximumLength(128);

        RuleFor(x => x.Address)
            .NotEmpty()
            .MaximumLength(256);

        RuleFor(x => x.Description)
            .MaximumLength(512)
            .When(x => x.Description != null);

        RuleFor(x => x.Latitude)
            .Must(v => !double.IsNaN(v!.Value) && !double.IsInfinity(v.Value))
            .WithMessage("Latitude must be a finite number.")
            .InclusiveBetween(-90.0, 90.0)
            .When(x => x.Latitude.HasValue);

        RuleFor(x => x.Longitude)
            .Must(v => !double.IsNaN(v!.Value) && !double.IsInfinity(v.Value))
            .WithMessage("Longitude must be a finite number.")
            .InclusiveBetween(-180.0, 180.0)
            .When(x => x.Longitude.HasValue);

        RuleFor(x => x)
            .Must(x => x.Latitude.HasValue == x.Longitude.HasValue)
            .WithMessage("Latitude and Longitude must both be provided or both be omitted.");
    }
}
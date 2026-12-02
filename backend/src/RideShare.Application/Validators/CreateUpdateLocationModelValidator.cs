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
    }
}
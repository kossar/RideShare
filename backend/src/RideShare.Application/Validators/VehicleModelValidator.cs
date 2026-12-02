using FluentValidation;
using RideShare.Application.DTOs.Vehicle;

namespace RideShare.Application.Validators;

public class CreateUpdateVehicleModelValidator : AbstractValidator<CreateUpdateVehicleModel>
{
    public CreateUpdateVehicleModelValidator()
    {
        RuleFor(x => x.Make)
            .MaximumLength(128)
            .When(x => x.Make != null);

        RuleFor(x => x.Model)
            .MaximumLength(128)
            .When(x => x.Model != null);

        RuleFor(x => x.Number)
            .NotEmpty()
            .MaximumLength(32);
    }
}

public class VehicleModelValidator : AbstractValidator<VehicleModel>
{
    public VehicleModelValidator()
    {
        RuleFor(x => x.Make)
            .MaximumLength(128)
            .When(x => x.Make != null);

        RuleFor(x => x.Model)
            .MaximumLength(128)
            .When(x => x.Model != null);

        RuleFor(x => x.Number)
            .NotEmpty()
            .MaximumLength(32);
    }
}
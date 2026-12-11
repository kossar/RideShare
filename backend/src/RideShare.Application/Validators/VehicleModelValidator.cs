using FluentValidation;
using RideShare.Application.DTOs.Vehicle;

namespace RideShare.Application.Validators;

public abstract class VehicleRequestValidatorBase<T> : AbstractValidator<T> where T : IVehicleRequest
{
    protected VehicleRequestValidatorBase()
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

public class CreateUpdateVehicleModelValidator : VehicleRequestValidatorBase<CreateUpdateVehicleModel>;

public class UpdateVehicleRequestValidator : VehicleRequestValidatorBase<UpdateVehicleRequest>;
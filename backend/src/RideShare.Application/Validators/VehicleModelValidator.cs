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

        RuleFor(x => x.Color)
            .MaximumLength(64)
            .When(x => x.Color != null);

        RuleFor(x => x.DefaultSeatCount)
            .InclusiveBetween(1, 50)
            .When(x => x.DefaultSeatCount.HasValue);

        RuleFor(x => x.Number)
            .NotEmpty()
            .MaximumLength(32);
    }
}

public class CreateUpdateVehicleModelValidator : VehicleRequestValidatorBase<CreateUpdateVehicleModel>;

public class UpdateVehicleRequestValidator : VehicleRequestValidatorBase<UpdateVehicleRequest>;
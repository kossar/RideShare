using FluentValidation;
using RideShare.Application.DTOs.Transport;

namespace RideShare.Application.Validators;

public class OfferForNeedRequestValidator : AbstractValidator<OfferForNeedRequest>
{
    public OfferForNeedRequestValidator()
    {
        RuleFor(x => x.ExistingOfferId)
            .NotEqual(Guid.Empty)
            .When(x => x.ExistingOfferId.HasValue);

        RuleFor(x => x.VehicleId)
            .Null()
            .WithMessage("VehicleId cannot be provided when ExistingOfferId is specified.")
            .When(x => x.ExistingOfferId.HasValue);

        RuleFor(x => x.Vehicle)
            .Null()
            .WithMessage("Vehicle details cannot be provided when ExistingOfferId is specified.")
            .When(x => x.ExistingOfferId.HasValue);

        RuleFor(x => x.PickupStopId)
            .NotEqual(Guid.Empty)
            .When(x => x.PickupStopId.HasValue);

        RuleFor(x => x.DropoffStopId)
            .NotEqual(Guid.Empty)
            .When(x => x.DropoffStopId.HasValue);

        RuleFor(x => x.PickupStopId)
            .Null()
            .WithMessage("PickupStopId can only be specified when ExistingOfferId is provided.")
            .When(x => !x.ExistingOfferId.HasValue);

        RuleFor(x => x.DropoffStopId)
            .Null()
            .WithMessage("DropoffStopId can only be specified when ExistingOfferId is provided.")
            .When(x => !x.ExistingOfferId.HasValue);

        RuleFor(x => x)
            .Must(x => x.PickupStopId!.Value != x.DropoffStopId!.Value)
            .WithMessage("PickupStopId and DropoffStopId cannot be the same stop.")
            .When(x => x.PickupStopId.HasValue && x.DropoffStopId.HasValue);

        RuleFor(x => x.VehicleId)
            .NotEqual(Guid.Empty)
            .When(x => !x.ExistingOfferId.HasValue && x.VehicleId.HasValue);

        RuleFor(x => x.Vehicle)
            .NotNull()
            .WithMessage("Either VehicleId or Vehicle details must be provided.")
            .When(x => !x.ExistingOfferId.HasValue && !x.VehicleId.HasValue);

        RuleFor(x => x.Vehicle!)
            .SetValidator(new CreateUpdateVehicleModelValidator())
            .When(x => !x.ExistingOfferId.HasValue && x.Vehicle != null);

        RuleFor(x => x.AvailableSeatCount)
            .NotNull()
            .GreaterThan(0)
            .LessThanOrEqualTo(50)
            .When(x => !x.ExistingOfferId.HasValue);

        RuleFor(x => x.AvailableSeatCount)
            .GreaterThan(0)
            .LessThanOrEqualTo(50)
            .When(x => x.ExistingOfferId.HasValue && x.AvailableSeatCount.HasValue);

        RuleFor(x => x.Price)
            .NotNull()
            .GreaterThanOrEqualTo(0)
            .LessThanOrEqualTo(9_999_999.99m)
            .When(x => !x.ExistingOfferId.HasValue);

        RuleFor(x => x.Price)
            .GreaterThanOrEqualTo(0)
            .LessThanOrEqualTo(9_999_999.99m)
            .When(x => x.ExistingOfferId.HasValue && x.Price.HasValue);

        RuleFor(x => x.Description)
            .MaximumLength(512)
            .When(x => x.Description != null);
    }
}

public class RequestForOfferRequestValidator : AbstractValidator<RequestForOfferRequest>
{
    public RequestForOfferRequestValidator()
    {
        RuleFor(x => x.PersonCount)
            .GreaterThan(0)
            .LessThanOrEqualTo(50);

        RuleFor(x => x.Price)
            .GreaterThanOrEqualTo(0)
            .LessThanOrEqualTo(9_999_999.99m)
            .When(x => x.Price.HasValue);

        RuleFor(x => x.Description)
            .MaximumLength(512)
            .When(x => x.Description != null);

        RuleFor(x => x.PickupStopId)
            .NotEqual(Guid.Empty)
            .When(x => x.PickupStopId.HasValue);

        RuleFor(x => x.DropoffStopId)
            .NotEqual(Guid.Empty)
            .When(x => x.DropoffStopId.HasValue);

        RuleFor(x => x)
            .Must(x => x.PickupStopId!.Value != x.DropoffStopId!.Value)
            .WithMessage("PickupStopId and DropoffStopId cannot be the same stop.")
            .When(x => x.PickupStopId.HasValue && x.DropoffStopId.HasValue);
    }
}

public class UpdateTransportRequestValidator : AbstractValidator<UpdateTransportRequest>
{
    public UpdateTransportRequestValidator()
    {
        RuleFor(x => x.PersonCount)
            .GreaterThan(0)
            .LessThanOrEqualTo(50);

        RuleFor(x => x.Price)
            .GreaterThanOrEqualTo(0)
            .LessThanOrEqualTo(9_999_999.99m)
            .When(x => x.Price.HasValue);

        RuleFor(x => x.Description)
            .MaximumLength(512)
            .When(x => x.Description != null);
    }
}

public class CancelTransportRequestValidator : AbstractValidator<CancelTransportRequest>
{
    public const int MaxReasonLength = 300;

    public CancelTransportRequestValidator()
    {
        RuleFor(x => x.Reason)
            .MaximumLength(MaxReasonLength)
            .When(x => x.Reason != null);
    }
}

public class ReportNoShowRequestValidator : AbstractValidator<ReportNoShowRequest>
{
    public const int MaxReasonLength = 300;

    public ReportNoShowRequestValidator()
    {
        RuleFor(x => x.Reason)
            .MaximumLength(MaxReasonLength)
            .When(x => x.Reason != null);
    }
}

public class DisputeNoShowRequestValidator : AbstractValidator<DisputeNoShowRequest>
{
    public const int MaxReasonLength = 500;

    public DisputeNoShowRequestValidator()
    {
        RuleFor(x => x.Reason)
            .NotEmpty()
            .WithMessage("Dispute reason is required.")
            .Must(r => !string.IsNullOrWhiteSpace(r))
            .WithMessage("Dispute reason is required.")
            .MaximumLength(MaxReasonLength)
            .WithMessage($"Dispute reason cannot exceed {MaxReasonLength} characters.");
    }
}
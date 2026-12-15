using FluentValidation;
using RideShare.Application.DTOs.Transport;
using RideShare.Application.Helpers;
using RideShare.Domain.Enums;

namespace RideShare.Application.Validators;

public class TransportMatchFilterQueryValidator : AbstractValidator<TransportMatchFilterQuery>
{
    public TransportMatchFilterQueryValidator()
    {
        RuleFor(x => x.Status)
            .Must(v => EnumParsingHelper.TryParseNamed<ETransportStatus>(v, out _))
            .OverridePropertyName("status")
            .WithMessage("Status must be one of: Submitted, Accepted, Denied, Completed, Cancelled, NoShow, Expired.")
            .When(x => !string.IsNullOrWhiteSpace(x.Status));
    }
}
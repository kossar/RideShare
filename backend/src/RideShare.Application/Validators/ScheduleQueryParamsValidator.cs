using FluentValidation;
using RideShare.Application.DTOs.Transport;
using RideShare.Application.Helpers;

namespace RideShare.Application.Validators;

internal static class ScheduleValidationRules
{
    public static IRuleBuilderOptions<T, string?> ValidOptionalScheduleRole<T>(this IRuleBuilder<T, string?> ruleBuilder) =>
        ruleBuilder
            .Must(v => EnumParsingHelper.TryParseNamed<ScheduleRoleFilter>(v, out _))
            .OverridePropertyName("role")
            .WithMessage("Role must be one of: Passenger, Driver.");
}

public class ScheduleQueryParamsValidator : AbstractValidator<ScheduleQueryParams>
{
    public ScheduleQueryParamsValidator()
    {
        RuleFor(x => x.Timeframe)
            .Must(v => EnumParsingHelper.TryParseNamed<ScheduleTimeframeFilter>(v, out _))
            .OverridePropertyName("timeframe")
            .WithMessage("Timeframe must be one of: upcoming, past, all.")
            .When(x => !string.IsNullOrWhiteSpace(x.Timeframe));

        RuleFor(x => x.Role)
            .ValidOptionalScheduleRole()
            .When(x => !string.IsNullOrWhiteSpace(x.Role));

        RuleFor(x => x.Status)
            .Must(v => EnumParsingHelper.TryParseNamed<ScheduleStatusFilter>(v, out _))
            .OverridePropertyName("status")
            .WithMessage("Status must be one of: Open, Submitted, Accepted, Denied, Completed, Cancelled, NoShow, Expired, CancelledOrDenied.")
            .When(x => !string.IsNullOrWhiteSpace(x.Status));
    }
}

public class ScheduleNeedsActionCountQueryValidator : AbstractValidator<ScheduleNeedsActionCountQuery>
{
    public ScheduleNeedsActionCountQueryValidator()
    {
        RuleFor(x => x.Role)
            .ValidOptionalScheduleRole()
            .When(x => !string.IsNullOrWhiteSpace(x.Role));
    }
}
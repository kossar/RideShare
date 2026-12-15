using FluentValidation;
using RideShare.Application.DTOs.Ad;

namespace RideShare.Application.Validators;

public class MyAdsQueryParamsValidator : AbstractValidator<MyAdsQueryParams>
{
    public MyAdsQueryParamsValidator()
    {
        RuleFor(x => x.Status)
            .Must(AdFilterParams.IsValidMyAdStatus)
            .OverridePropertyName("status")
            .WithMessage("Status must be one of: active, past, all.")
            .When(x => !string.IsNullOrWhiteSpace(x.Status));
    }
}
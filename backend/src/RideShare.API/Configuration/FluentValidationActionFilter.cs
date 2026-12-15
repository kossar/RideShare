using FluentValidation;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using RideShare.Application.DTOs.Common;

namespace RideShare.API.Configuration;

/// <summary>
/// Automatically validates action arguments using registered FluentValidation validators
/// and returns RFC 7807 <see cref="ValidationProblemDetails"/> (HTTP 400) on failure.
/// </summary>
public class FluentValidationActionFilter : IAsyncActionFilter
{
    /// <inheritdoc />
    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var cancellationToken = context.HttpContext.RequestAborted;

        foreach (var argument in context.ActionArguments.Values)
        {
            if (argument is null)
            {
                continue;
            }

            var validatorType = typeof(IValidator<>).MakeGenericType(argument.GetType());
            if (context.HttpContext.RequestServices.GetService(validatorType) is not IValidator validator)
            {
                continue;
            }

            var validationContext = new ValidationContext<object>(argument);
            var validationResult = await validator.ValidateAsync(validationContext, cancellationToken);
            if (!validationResult.IsValid)
            {
                var errors = validationResult.Errors
                    .GroupBy(e => e.PropertyName)
                    .ToDictionary(
                        g => g.Key,
                        g => g.Select(e => e.ErrorMessage).Distinct().ToArray());

                var problemDetails = ApiProblemDetails.CreateValidation(
                    context.HttpContext,
                    errors,
                    title: "One or more validation errors occurred.",
                    errorCode: ApiErrorCodes.ValidationFailed);

                await ApiProblemDetails.WriteProblemAsync(
                    context.HttpContext,
                    problemDetails,
                    cancellationToken);
                context.Result = new EmptyResult();
                return;
            }
        }

        await next();
    }
}
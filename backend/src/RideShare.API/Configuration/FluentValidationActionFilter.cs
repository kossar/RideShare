using System.Text.Json;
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
                    .GroupBy(e => NormalizePropertyName(e.PropertyName))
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

    internal static string NormalizePropertyName(string? propertyName)
    {
        if (string.IsNullOrEmpty(propertyName))
        {
            return string.Empty;
        }

        var segments = propertyName.Split('.');
        for (var i = 0; i < segments.Length; i++)
        {
            segments[i] = NormalizeSegment(segments[i]);
        }

        return string.Join('.', segments);
    }

    private static string NormalizeSegment(string segment)
    {
        if (string.IsNullOrEmpty(segment))
        {
            return segment;
        }

        var bracketIndex = segment.IndexOf('[');
        if (bracketIndex < 0)
        {
            return JsonNamingPolicy.CamelCase.ConvertName(segment);
        }

        if (bracketIndex == 0)
        {
            return segment;
        }

        var namePart = segment[..bracketIndex];
        var suffix = segment[bracketIndex..];
        return JsonNamingPolicy.CamelCase.ConvertName(namePart) + suffix;
    }
}
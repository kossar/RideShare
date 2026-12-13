using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using RideShare.Application.DTOs.Common;

namespace RideShare.API.Configuration;

/// <summary>
/// Validates that an optional payload <c>Id</c> on <see cref="IHasOptionalId"/> requests matches
/// the route <c>id</c> parameter, returning RFC 7807 <see cref="ValidationProblemDetails"/> on mismatch.
/// </summary>
public sealed class RouteBodyIdMatchFilter : IActionFilter
{
    /// <inheritdoc />
    public void OnActionExecuting(ActionExecutingContext context)
    {
        if (!context.RouteData.Values.TryGetValue("id", out var rawRouteId)
            || !Guid.TryParse(rawRouteId?.ToString(), out var routeId))
        {
            return;
        }

        foreach (var argument in context.ActionArguments.Values)
        {
            if (argument is IHasOptionalId payload
                && payload.Id.HasValue
                && payload.Id.Value != routeId)
            {
                var errors = new Dictionary<string, string[]>
                {
                    ["id"] = ["Route ID does not match payload ID."]
                };
                var problem = ApiProblemDetails.CreateValidation(
                    context.HttpContext,
                    errors,
                    title: "Route ID does not match payload ID.",
                    errorCode: ApiErrorCodes.RouteBodyIdMismatch);

                context.Result = ApiProblemDetails.ToActionResult(problem);
                return;
            }
        }
    }

    /// <inheritdoc />
    public void OnActionExecuted(ActionExecutedContext context)
    {
    }
}
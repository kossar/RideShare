using Microsoft.AspNetCore.Mvc;
using RideShare.Application.DTOs.Common;

namespace RideShare.API.Configuration;

/// <summary>
/// Helpers for returning consistent RFC 7807 <see cref="ProblemDetails"/> responses from API controllers.
/// </summary>
public static class ControllerProblemExtensions
{
    private const string ProblemJsonMediaType = "application/problem+json";

    /// <summary>
    /// Creates an RFC 7807 <see cref="ProblemDetails"/> <see cref="ActionResult"/> with
    /// <c>application/problem+json</c> content type, status code, title, and request instance.
    /// </summary>
    public static ActionResult ProblemResponse(
        this ControllerBase controller,
        int statusCode,
        string title,
        string? detail = null,
        string? errorCode = null)
    {
        var problem = new ProblemDetails
        {
            Status = statusCode,
            Title = title,
            Detail = detail,
            Instance = controller.HttpContext?.Request.Path.Value
        };
        if (!string.IsNullOrWhiteSpace(errorCode))
        {
            problem.Extensions["code"] = errorCode;
        }

        return new ProblemDetailsResult(problem, statusCode);
    }

    /// <summary>
    /// Maps a failed <see cref="ServiceResult{T}"/> to an RFC 7807 <see cref="ProblemDetails"/> response.
    /// </summary>
    public static ActionResult ToProblemActionResult<T>(
        this ControllerBase controller,
        ServiceResult<T> result) => result.Outcome switch
        {
            ServiceOutcome.BadRequest => controller.ProblemResponse(
                StatusCodes.Status400BadRequest,
                result.ErrorMessage ?? "Bad request.",
                errorCode: result.ErrorCode),
            ServiceOutcome.Forbidden => controller.ProblemResponse(
                StatusCodes.Status403Forbidden,
                result.ErrorMessage ?? "Forbidden.",
                errorCode: result.ErrorCode),
            ServiceOutcome.NotFound => controller.ProblemResponse(
                StatusCodes.Status404NotFound,
                result.ErrorMessage ?? "Not found.",
                errorCode: result.ErrorCode),
            ServiceOutcome.Conflict => controller.ProblemResponse(
                StatusCodes.Status409Conflict,
                result.ErrorMessage ?? "Conflict.",
                errorCode: result.ErrorCode),
            _ => controller.ProblemResponse(
                StatusCodes.Status500InternalServerError,
                "An unexpected error occurred.")
        };

    private sealed class ProblemDetailsResult(ProblemDetails problem, int statusCode) : ActionResult
    {
        public override Task ExecuteResultAsync(ActionContext context)
        {
            context.HttpContext.Response.StatusCode = statusCode;
            return context.HttpContext.Response.WriteAsJsonAsync(
                problem,
                options: null,
                contentType: ProblemJsonMediaType,
                cancellationToken: context.HttpContext.RequestAborted);
        }
    }
}
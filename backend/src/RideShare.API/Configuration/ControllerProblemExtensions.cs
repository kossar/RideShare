using Microsoft.AspNetCore.Mvc;
using RideShare.Application.DTOs.Common;

namespace RideShare.API.Configuration;

/// <summary>
/// Helpers for returning consistent RFC 7807 <see cref="ProblemDetails"/> and
/// <see cref="ValidationProblemDetails"/> responses from API controllers.
/// </summary>
public static class ControllerProblemExtensions
{
    /// <summary>
    /// Creates an RFC 7807 <see cref="ProblemDetails"/> <see cref="ActionResult"/> with
    /// <c>application/problem+json</c> content type, status code, title, request instance,
    /// <c>type</c>, <c>traceId</c>, <c>correlationId</c>, and machine-readable <c>code</c>.
    /// </summary>
    public static ActionResult ProblemResponse(
        this ControllerBase controller,
        int statusCode,
        string title,
        string? detail = null,
        string? errorCode = null)
    {
        var problem = ApiProblemDetails.Create(
            controller.HttpContext,
            statusCode,
            title,
            detail,
            errorCode);

        return ApiProblemDetails.ToActionResult(problem);
    }

    /// <summary>
    /// Creates an RFC 7807 HTTP 400 <see cref="ValidationProblemDetails"/> <see cref="ActionResult"/>
    /// with an <c>errors</c> map and consistent extensions.
    /// </summary>
    public static ActionResult ValidationProblemResponse(
        this ControllerBase controller,
        string title,
        string field = "",
        string? detail = null,
        string? errorCode = null)
    {
        var errors = new Dictionary<string, string[]>
        {
            [field] = [title]
        };

        var problem = ApiProblemDetails.CreateValidation(
            controller.HttpContext,
            errors,
            title: title,
            detail: detail,
            errorCode: errorCode ?? ApiErrorCodes.BadRequest);

        return ApiProblemDetails.ToActionResult(problem);
    }

    /// <summary>
    /// Creates an RFC 7807 HTTP 400 <see cref="ValidationProblemDetails"/> <see cref="ActionResult"/>
    /// from one or more error messages.
    /// </summary>
    public static ActionResult ValidationProblemResponse(
        this ControllerBase controller,
        IReadOnlyCollection<string> errorMessages,
        string fallbackTitle = "Bad request.",
        string field = "",
        string? detail = null,
        string? errorCode = null)
    {
        var messages = errorMessages.Where(m => !string.IsNullOrWhiteSpace(m)).ToArray();
        var title = messages.Length > 0 ? string.Join(" ", messages) : fallbackTitle;
        var errors = new Dictionary<string, string[]>
        {
            [field] = messages.Length > 0 ? messages : [fallbackTitle]
        };

        var problem = ApiProblemDetails.CreateValidation(
            controller.HttpContext,
            errors,
            title: title,
            detail: detail,
            errorCode: errorCode ?? ApiErrorCodes.BadRequest);

        return ApiProblemDetails.ToActionResult(problem);
    }

    /// <summary>
    /// Maps a failed <see cref="ServiceResult{T}"/> to an RFC 7807 <see cref="ProblemDetails"/>
    /// or <see cref="ValidationProblemDetails"/> response.
    /// </summary>
    public static ActionResult ToProblemActionResult<T>(
        this ControllerBase controller,
        ServiceResult<T> result) => result.Outcome switch
        {
            ServiceOutcome.BadRequest => controller.ValidationProblemResponse(
                result.ErrorMessage ?? "Bad request.",
                errorCode: result.ErrorCode ?? ApiErrorCodes.BadRequest),
            ServiceOutcome.Forbidden => controller.ProblemResponse(
                StatusCodes.Status403Forbidden,
                result.ErrorMessage ?? "Forbidden.",
                errorCode: result.ErrorCode ?? ApiErrorCodes.Forbidden),
            ServiceOutcome.NotFound => controller.ProblemResponse(
                StatusCodes.Status404NotFound,
                result.ErrorMessage ?? "Not found.",
                errorCode: result.ErrorCode ?? ApiErrorCodes.NotFound),
            ServiceOutcome.Conflict => controller.ProblemResponse(
                StatusCodes.Status409Conflict,
                result.ErrorMessage ?? "Conflict.",
                errorCode: result.ErrorCode ?? ApiErrorCodes.Conflict),
            _ => controller.ProblemResponse(
                StatusCodes.Status500InternalServerError,
                "An unexpected error occurred.",
                errorCode: result.ErrorCode ?? ApiErrorCodes.InternalError)
        };
}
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
    /// Maps a failed <see cref="ServiceResult"/> to an RFC 7807 <see cref="ProblemDetails"/>
    /// or <see cref="ValidationProblemDetails"/> response.
    /// </summary>
    public static ActionResult ToProblemActionResult(
        this ControllerBase controller,
        ServiceResult result) =>
        ToProblemActionResultCore(
            controller,
            result.Outcome,
            result.ErrorMessage,
            result.Errors,
            result.ErrorCode);

    /// <summary>
    /// Maps a failed <see cref="ServiceResult{T}"/> to an RFC 7807 <see cref="ProblemDetails"/>
    /// or <see cref="ValidationProblemDetails"/> response.
    /// </summary>
    public static ActionResult ToProblemActionResult<T>(
        this ControllerBase controller,
        ServiceResult<T> result) where T : notnull =>
        ToProblemActionResultCore(
            controller,
            result.Outcome,
            result.ErrorMessage,
            result.Errors,
            result.ErrorCode);

    /// <summary>
    /// Maps a <see cref="ServiceResult{T}"/> to HTTP 200 OK with payload on success, or an RFC 7807 problem response on failure.
    /// </summary>
    public static ActionResult<T> ToActionResult<T>(
        this ControllerBase controller,
        ServiceResult<T> result) where T : notnull =>
        result.Match<ActionResult<T>>(
            data => controller.Ok(data),
            failure => controller.ToProblemActionResult(failure));

    /// <summary>
    /// Maps a <see cref="ServiceResult{T}"/> to HTTP 201 Created with payload on success, or an RFC 7807 problem response on failure.
    /// </summary>
    public static ActionResult<T> ToCreatedActionResult<T>(
        this ControllerBase controller,
        ServiceResult<T> result) where T : notnull =>
        result.Match<ActionResult<T>>(
            data => controller.StatusCode(StatusCodes.Status201Created, data),
            failure => controller.ToProblemActionResult(failure));

    /// <summary>
    /// Maps a <see cref="ServiceResult{T}"/> to HTTP 201 Created with a Location header via <c>CreatedAtAction</c> on success,
    /// or an RFC 7807 problem response on failure.
    /// </summary>
    public static ActionResult<T> ToCreatedActionResult<T>(
        this ControllerBase controller,
        ServiceResult<T> result,
        string actionName,
        Func<T, object?> routeValuesFactory) where T : notnull
    {
        ArgumentNullException.ThrowIfNull(routeValuesFactory);
        return result.Match<ActionResult<T>>(
            data => controller.CreatedAtAction(actionName, routeValuesFactory(data), data),
            failure => controller.ToProblemActionResult(failure));
    }

    /// <summary>
    /// Maps a <see cref="ServiceResult"/> to HTTP 204 No Content on success, or an RFC 7807 problem response on failure.
    /// </summary>
    public static ActionResult ToNoContentActionResult(
        this ControllerBase controller,
        ServiceResult result) =>
        result.Match<ActionResult>(
            () => controller.NoContent(),
            failure => controller.ToProblemActionResult(failure));

    private static ActionResult ToProblemActionResultCore(
        ControllerBase controller,
        ServiceOutcome outcome,
        string? errorMessage,
        IReadOnlyList<string> errors,
        string? errorCode) => outcome switch
        {
            ServiceOutcome.Success => throw new InvalidOperationException(
                "Cannot map a successful ServiceResult to a ProblemDetails response."),
            ServiceOutcome.BadRequest => controller.ValidationProblemResponse(
                errors,
                fallbackTitle: errorMessage ?? "Bad request.",
                errorCode: errorCode ?? ApiErrorCodes.BadRequest),
            ServiceOutcome.Unauthorized => controller.ProblemResponse(
                StatusCodes.Status401Unauthorized,
                errorMessage ?? "Unauthorized.",
                errorCode: errorCode ?? ApiErrorCodes.Unauthorized),
            ServiceOutcome.LockedOut => controller.ProblemResponse(
                StatusCodes.Status423Locked,
                errorMessage ?? "Account is locked.",
                errorCode: errorCode ?? ApiErrorCodes.AccountLocked),
            ServiceOutcome.Forbidden => controller.ProblemResponse(
                StatusCodes.Status403Forbidden,
                errorMessage ?? "Forbidden.",
                errorCode: errorCode ?? ApiErrorCodes.Forbidden),
            ServiceOutcome.NotFound => controller.ProblemResponse(
                StatusCodes.Status404NotFound,
                errorMessage ?? "Not found.",
                errorCode: errorCode ?? ApiErrorCodes.NotFound),
            ServiceOutcome.Conflict => controller.ProblemResponse(
                StatusCodes.Status409Conflict,
                errorMessage ?? "Conflict.",
                errorCode: errorCode ?? ApiErrorCodes.Conflict),
            _ => controller.ProblemResponse(
                StatusCodes.Status500InternalServerError,
                "An unexpected error occurred.",
                errorCode: errorCode ?? ApiErrorCodes.InternalError)
        };
}
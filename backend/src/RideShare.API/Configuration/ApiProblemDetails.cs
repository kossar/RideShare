using System.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using RideShare.Application.DTOs.Common;

namespace RideShare.API.Configuration;

/// <summary>
/// Centralized helpers for creating, enriching, and writing RFC 7807 <see cref="ProblemDetails"/>
/// and <see cref="ValidationProblemDetails"/> responses with consistent metadata and extensions.
/// </summary>
public static class ApiProblemDetails
{
    /// <summary>
    /// Standard RFC 7807 media type for Problem Details JSON responses.
    /// </summary>
    public const string MediaType = "application/problem+json";

    /// <summary>
    /// Ensures <paramref name="problem"/> includes consistent <c>status</c>, <c>type</c>, <c>title</c>,
    /// <c>instance</c>, <c>traceId</c>, <c>correlationId</c>, and machine-readable <c>code</c> properties.
    /// </summary>
    public static void Enrich(
        ProblemDetails problem,
        HttpContext? httpContext,
        string? errorCode = null)
    {
        var status = problem.Status
            ?? (httpContext?.Response.StatusCode is >= 400 ? httpContext.Response.StatusCode : StatusCodes.Status500InternalServerError);
        problem.Status ??= status;

        if (string.IsNullOrWhiteSpace(problem.Type))
        {
            problem.Type = GetDefaultType(status);
        }

        if (string.IsNullOrWhiteSpace(problem.Title))
        {
            problem.Title = GetDefaultTitle(status);
        }

        if (string.IsNullOrWhiteSpace(problem.Instance) && httpContext?.Request.Path.Value is { Length: > 0 } path)
        {
            problem.Instance = path;
        }

        if (httpContext != null)
        {
            var correlationId = httpContext.TraceIdentifier;
            var traceId = Activity.Current?.TraceId.ToString() ?? correlationId;

            if (!problem.Extensions.ContainsKey("traceId"))
            {
                problem.Extensions["traceId"] = traceId;
            }

            if (!problem.Extensions.ContainsKey("correlationId"))
            {
                problem.Extensions["correlationId"] = correlationId;
            }
        }

        if (!string.IsNullOrWhiteSpace(errorCode))
        {
            problem.Extensions["code"] = errorCode;
        }
        else if (!problem.Extensions.TryGetValue("code", out var existingCode)
                 || existingCode is null
                 || string.IsNullOrWhiteSpace(existingCode.ToString()))
        {
            problem.Extensions["code"] = GetDefaultCode(status, problem is ValidationProblemDetails);
        }
    }

    /// <summary>
    /// Creates an enriched <see cref="ProblemDetails"/> instance.
    /// </summary>
    public static ProblemDetails Create(
        HttpContext? httpContext,
        int statusCode,
        string? title = null,
        string? detail = null,
        string? errorCode = null)
    {
        var problem = new ProblemDetails
        {
            Status = statusCode,
            Title = title,
            Detail = detail,
            Instance = httpContext?.Request.Path.Value
        };

        Enrich(problem, httpContext, errorCode);
        return problem;
    }

    /// <summary>
    /// Creates an enriched <see cref="ValidationProblemDetails"/> instance.
    /// </summary>
    public static ValidationProblemDetails CreateValidation(
        HttpContext? httpContext,
        IDictionary<string, string[]> errors,
        string? title = null,
        string? detail = null,
        string? errorCode = null)
    {
        var problem = new ValidationProblemDetails(errors)
        {
            Status = StatusCodes.Status400BadRequest,
            Detail = detail,
            Instance = httpContext?.Request.Path.Value
        };

        if (!string.IsNullOrWhiteSpace(title))
        {
            problem.Title = title;
        }

        Enrich(problem, httpContext, errorCode ?? ApiErrorCodes.ValidationFailed);
        return problem;
    }

    /// <summary>
    /// Enriches and writes a <see cref="ProblemDetails"/> (or <see cref="ValidationProblemDetails"/>) response
    /// using its runtime type so subclass properties such as <c>errors</c> are preserved.
    /// </summary>
    public static Task WriteProblemAsync(
        HttpContext httpContext,
        ProblemDetails problem,
        CancellationToken cancellationToken = default)
    {
        Enrich(problem, httpContext);
        var statusCode = problem.Status ?? StatusCodes.Status500InternalServerError;
        httpContext.Response.StatusCode = statusCode;

        return httpContext.Response.WriteAsJsonAsync(
            problem,
            problem.GetType(),
            options: null,
            contentType: MediaType,
            cancellationToken: cancellationToken);
    }

    /// <summary>
    /// Creates, enriches, and writes a <see cref="ProblemDetails"/> response for the given status code.
    /// </summary>
    public static Task WriteProblemAsync(
        HttpContext httpContext,
        int statusCode,
        string title,
        string? errorCode = null,
        string? detail = null,
        CancellationToken cancellationToken = default)
    {
        var problem = Create(httpContext, statusCode, title, detail, errorCode);
        return WriteProblemAsync(httpContext, problem, cancellationToken);
    }

    /// <summary>
    /// Detects request body / multipart length limit errors captured in <paramref name="modelState"/>
    /// by MVC form model binders so they return <c>413 Payload Too Large</c> instead of <c>400</c>.
    /// </summary>
    public static ProblemDetails? TryCreateFormSizeLimitProblem(
        HttpContext httpContext,
        ModelStateDictionary modelState)
    {
        foreach (var entry in modelState.Values)
        {
            foreach (var error in entry.Errors)
            {
                if (error.Exception is BadHttpRequestException badRequestEx
                    && badRequestEx.StatusCode == StatusCodes.Status413PayloadTooLarge)
                {
                    return Create(
                        httpContext,
                        StatusCodes.Status413PayloadTooLarge,
                        GetDefaultTitle(StatusCodes.Status413PayloadTooLarge),
                        errorCode: ApiErrorCodes.PayloadTooLarge);
                }

                if (error.Exception is InvalidDataException invalidDataEx
                    && IsPayloadTooLargeMessage(invalidDataEx.Message))
                {
                    return Create(
                        httpContext,
                        StatusCodes.Status413PayloadTooLarge,
                        GetDefaultTitle(StatusCodes.Status413PayloadTooLarge),
                        errorCode: ApiErrorCodes.PayloadTooLarge);
                }

                if (!string.IsNullOrEmpty(error.ErrorMessage) && IsPayloadTooLargeMessage(error.ErrorMessage))
                {
                    return Create(
                        httpContext,
                        StatusCodes.Status413PayloadTooLarge,
                        GetDefaultTitle(StatusCodes.Status413PayloadTooLarge),
                        errorCode: ApiErrorCodes.PayloadTooLarge);
                }
            }
        }

        return null;
    }

    /// <summary>
    /// Creates, enriches, and writes a <see cref="ProblemDetails"/> response for an unhandled exception,
    /// preserving client error status codes from <see cref="BadHttpRequestException"/> and multipart
    /// <see cref="InvalidDataException"/> while hiding internal failure details on 500 responses.
    /// </summary>
    public static Task WriteExceptionProblemAsync(
        HttpContext httpContext,
        Exception? exception,
        CancellationToken cancellationToken = default)
    {
        var (statusCode, title, errorCode) = ResolveExceptionProblem(httpContext, exception);
        return WriteProblemAsync(httpContext, statusCode, title, errorCode, cancellationToken: cancellationToken);
    }

    internal static (int StatusCode, string Title, string ErrorCode) ResolveExceptionProblem(
        HttpContext httpContext,
        Exception? exception)
    {
        if (exception is BadHttpRequestException badRequestEx)
        {
            var statusCode = badRequestEx.StatusCode is >= 400 and < 500
                ? badRequestEx.StatusCode
                : StatusCodes.Status400BadRequest;
            return (statusCode, GetDefaultTitle(statusCode), GetDefaultCode(statusCode));
        }

        if (exception is InvalidDataException invalidDataEx && IsMultipartOrFormException(httpContext, invalidDataEx))
        {
            var statusCode = IsPayloadTooLargeMessage(invalidDataEx.Message)
                ? StatusCodes.Status413PayloadTooLarge
                : StatusCodes.Status400BadRequest;
            return (statusCode, GetDefaultTitle(statusCode), GetDefaultCode(statusCode));
        }

        return (
            StatusCodes.Status500InternalServerError,
            GetDefaultTitle(StatusCodes.Status500InternalServerError),
            ApiErrorCodes.InternalError);
    }

    private static bool IsPayloadTooLargeMessage(string? message) =>
        !string.IsNullOrEmpty(message)
        && (message.Contains("Multipart body length limit", StringComparison.OrdinalIgnoreCase)
            || message.Contains("Request body too large", StringComparison.OrdinalIgnoreCase));

    private static bool IsMultipartOrFormException(HttpContext httpContext, InvalidDataException exception) =>
        httpContext.Request.HasFormContentType
        || (httpContext.Request.ContentType?.StartsWith("multipart/", StringComparison.OrdinalIgnoreCase) ?? false)
        || exception.Source is "Microsoft.AspNetCore.Http" or "Microsoft.AspNetCore.WebUtilities";

    /// <summary>
    /// Creates an <see cref="ActionResult"/> that writes <paramref name="problem"/> with
    /// <c>application/problem+json</c> media type regardless of controller <c>[Produces]</c> filters.
    /// </summary>
    public static ActionResult ToActionResult(ProblemDetails problem) =>
        new ProblemDetailsActionResult(problem);

    /// <summary>
    /// Gets the RFC reference URI for a given HTTP status code.
    /// </summary>
    public static string GetDefaultType(int statusCode) => statusCode switch
    {
        StatusCodes.Status400BadRequest => "https://tools.ietf.org/html/rfc9110#section-15.5.1",
        StatusCodes.Status401Unauthorized => "https://tools.ietf.org/html/rfc9110#section-15.5.2",
        StatusCodes.Status403Forbidden => "https://tools.ietf.org/html/rfc9110#section-15.5.4",
        StatusCodes.Status404NotFound => "https://tools.ietf.org/html/rfc9110#section-15.5.5",
        StatusCodes.Status405MethodNotAllowed => "https://tools.ietf.org/html/rfc9110#section-15.5.6",
        StatusCodes.Status409Conflict => "https://tools.ietf.org/html/rfc9110#section-15.5.10",
        StatusCodes.Status413PayloadTooLarge => "https://tools.ietf.org/html/rfc9110#section-15.5.14",
        StatusCodes.Status415UnsupportedMediaType => "https://tools.ietf.org/html/rfc9110#section-15.5.16",
        StatusCodes.Status423Locked => "https://tools.ietf.org/html/rfc4918#section-11.3",
        StatusCodes.Status429TooManyRequests => "https://tools.ietf.org/html/rfc6585#section-4",
        StatusCodes.Status500InternalServerError => "https://tools.ietf.org/html/rfc9110#section-15.6.1",
        _ => $"https://httpstatuses.io/{statusCode}"
    };

    /// <summary>
    /// Gets a default human-readable title for a given HTTP status code.
    /// </summary>
    public static string GetDefaultTitle(int statusCode) => statusCode switch
    {
        StatusCodes.Status400BadRequest => "Bad request.",
        StatusCodes.Status401Unauthorized => "Authentication is required to access this resource.",
        StatusCodes.Status403Forbidden => "You do not have permission to access this resource.",
        StatusCodes.Status404NotFound => "The requested resource was not found.",
        StatusCodes.Status405MethodNotAllowed => "The HTTP method is not allowed for this endpoint.",
        StatusCodes.Status409Conflict => "A conflict occurred while processing the request.",
        StatusCodes.Status413PayloadTooLarge => "The request payload is too large.",
        StatusCodes.Status415UnsupportedMediaType => "The request media type is not supported.",
        StatusCodes.Status423Locked => "Account is locked.",
        StatusCodes.Status429TooManyRequests => "Too many requests. Please try again later.",
        StatusCodes.Status500InternalServerError => "An unexpected error occurred.",
        _ => "An error occurred while processing the request."
    };

    /// <summary>
    /// Gets the default machine-readable error code for an HTTP status code.
    /// </summary>
    public static string GetDefaultCode(int statusCode, bool isValidation = false) => statusCode switch
    {
        StatusCodes.Status400BadRequest => isValidation ? ApiErrorCodes.ValidationFailed : ApiErrorCodes.BadRequest,
        StatusCodes.Status401Unauthorized => ApiErrorCodes.Unauthorized,
        StatusCodes.Status403Forbidden => ApiErrorCodes.Forbidden,
        StatusCodes.Status404NotFound => ApiErrorCodes.NotFound,
        StatusCodes.Status405MethodNotAllowed => ApiErrorCodes.MethodNotAllowed,
        StatusCodes.Status409Conflict => ApiErrorCodes.Conflict,
        StatusCodes.Status413PayloadTooLarge => ApiErrorCodes.PayloadTooLarge,
        StatusCodes.Status415UnsupportedMediaType => ApiErrorCodes.UnsupportedMediaType,
        StatusCodes.Status423Locked => ApiErrorCodes.AccountLocked,
        StatusCodes.Status429TooManyRequests => ApiErrorCodes.RateLimitExceeded,
        StatusCodes.Status500InternalServerError => ApiErrorCodes.InternalError,
        _ => $"http_{statusCode}"
    };

    private sealed class ProblemDetailsActionResult(ProblemDetails problem) : ActionResult
    {
        public override Task ExecuteResultAsync(ActionContext context) =>
            WriteProblemAsync(
                context.HttpContext,
                problem,
                context.HttpContext.RequestAborted);
    }
}
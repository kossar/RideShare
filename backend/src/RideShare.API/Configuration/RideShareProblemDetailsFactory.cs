using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.Extensions.Options;
using RideShare.Application.DTOs.Common;

namespace RideShare.API.Configuration;

/// <summary>
/// Custom <see cref="ProblemDetailsFactory"/> ensuring MVC-generated <see cref="ProblemDetails"/> and
/// <see cref="ValidationProblemDetails"/> responses include consistent <c>type</c>, <c>traceId</c>,
/// <c>correlationId</c>, and machine-readable <c>code</c> extensions.
/// </summary>
public sealed class RideShareProblemDetailsFactory : ProblemDetailsFactory
{
    private readonly ApiBehaviorOptions _options;

    /// <summary>
    /// Initializes a new instance of <see cref="RideShareProblemDetailsFactory"/>.
    /// </summary>
    public RideShareProblemDetailsFactory(IOptions<ApiBehaviorOptions> options)
    {
        _options = options.Value;
    }

    /// <inheritdoc />
    public override ProblemDetails CreateProblemDetails(
        HttpContext httpContext,
        int? statusCode = null,
        string? title = null,
        string? type = null,
        string? detail = null,
        string? instance = null)
    {
        statusCode ??= StatusCodes.Status500InternalServerError;

        var problemDetails = new ProblemDetails
        {
            Status = statusCode,
            Title = title,
            Type = type,
            Detail = detail,
            Instance = instance
        };

        ApplyClientErrorDefaults(problemDetails, statusCode.Value);
        ApiProblemDetails.Enrich(problemDetails, httpContext);
        return problemDetails;
    }

    /// <inheritdoc />
    public override ValidationProblemDetails CreateValidationProblemDetails(
        HttpContext httpContext,
        ModelStateDictionary modelStateDictionary,
        int? statusCode = null,
        string? title = null,
        string? type = null,
        string? detail = null,
        string? instance = null)
    {
        ArgumentNullException.ThrowIfNull(modelStateDictionary);

        statusCode ??= StatusCodes.Status400BadRequest;

        var problemDetails = new ValidationProblemDetails(modelStateDictionary)
        {
            Status = statusCode,
            Type = type,
            Detail = detail,
            Instance = instance
        };

        if (title != null)
        {
            problemDetails.Title = title;
        }

        ApplyClientErrorDefaults(problemDetails, statusCode.Value);
        var errorCode = statusCode.Value == StatusCodes.Status400BadRequest
            ? ApiErrorCodes.ValidationFailed
            : null;
        ApiProblemDetails.Enrich(problemDetails, httpContext, errorCode);
        return problemDetails;
    }

    private void ApplyClientErrorDefaults(ProblemDetails problemDetails, int statusCode)
    {
        if (_options.ClientErrorMapping.TryGetValue(statusCode, out var clientErrorData))
        {
            problemDetails.Title ??= clientErrorData.Title;
            problemDetails.Type ??= clientErrorData.Link;
        }
    }
}
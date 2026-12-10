using Asp.Versioning;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using RideShare.API.Configuration;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Moderation;
using RideShare.Application.DTOs.Transport;
using RideShare.Application.Services;

namespace RideShare.API.Controllers;

/// <summary>
/// Controller for submitting abuse reports on ride listings or users.
/// </summary>
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/[controller]")]
[ApiController]
[Authorize(AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme)]
public class ReportsController : ControllerBase
{
    private readonly IModerationService _moderationService;

    /// <summary>
    /// Initializes a new instance of <see cref="ReportsController"/>.
    /// </summary>
    public ReportsController(IModerationService moderationService)
    {
        _moderationService = moderationService;
    }

    /// <summary>
    /// Submits a report against a ride listing or user.
    /// </summary>
    [HttpPost]
    [Idempotent]
    [EnableRateLimiting("write")]
    [Consumes("application/json")]
    [Produces("application/json")]
    [ProducesResponseType(typeof(ReportModel), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
    public async Task<ActionResult<ReportModel>> CreateReport(
        [FromBody] CreateReportRequest request,
        CancellationToken cancellationToken = default)
    {
        var result = await _moderationService.CreateReportAsync(request, User.GetUserId()!.Value, cancellationToken);
        return result.Outcome == ServiceOutcome.Success
            ? StatusCode(StatusCodes.Status201Created, result.Data)
            : this.ToProblemActionResult(result);
    }
}
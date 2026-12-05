using Asp.Versioning;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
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
    [Consumes("application/json")]
    [Produces("application/json")]
    [ProducesResponseType(typeof(ReportModel), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(Message), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(Message), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ReportModel>> CreateReport(
        [FromBody] CreateReportRequest request,
        CancellationToken cancellationToken = default)
    {
        var result = await _moderationService.CreateReportAsync(request, User.GetUserId()!.Value, cancellationToken);
        return result.Outcome switch
        {
            TransportOutcome.Success => StatusCode(StatusCodes.Status201Created, result.Data),
            TransportOutcome.BadRequest => BadRequest(new Message(result.ErrorMessage ?? "Bad request.")),
            TransportOutcome.NotFound => NotFound(new Message(result.ErrorMessage ?? "Not found.")),
            _ => StatusCode(StatusCodes.Status500InternalServerError, new Message("Unexpected error."))
        };
    }
}
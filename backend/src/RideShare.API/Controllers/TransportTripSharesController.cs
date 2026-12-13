using Asp.Versioning;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using RideShare.API.Configuration;
using RideShare.Application.DTOs.Transport;
using RideShare.Application.Services;

namespace RideShare.API.Controllers;

/// <summary>
/// Controller for authenticated ride match calendar exports and trip safety share link management.
/// </summary>
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/Transports")]
[Tags("Transports")]
[ApiController]
[Authorize(AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme)]
public class TransportTripSharesController : ControllerBase
{
    private readonly ITripShareService _tripShareService;

    /// <summary>
    /// Initializes a new instance of <see cref="TransportTripSharesController"/>.
    /// </summary>
    public TransportTripSharesController(ITripShareService tripShareService)
    {
        _tripShareService = tripShareService;
    }

    /// <summary>
    /// Exports an accepted ride match as an RFC 5545 iCalendar (.ics) file for the authenticated participant.
    /// </summary>
    [HttpGet("{id:guid}/calendar.ics")]
    [Produces("text/calendar")]
    [ProducesResponseType(typeof(string), StatusCodes.Status200OK, "text/calendar")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> ExportCalendar(
        Guid id,
        CancellationToken cancellationToken = default)
    {
        var result = await _tripShareService.GetCalendarExportAsync(
            id,
            User.GetUserId()!.Value,
            cancellationToken);
        return result.Match<IActionResult>(
            file => File(file.Content, "text/calendar; charset=utf-8", file.FileName),
            failure => this.ToProblemActionResult(failure));
    }

    /// <summary>
    /// Creates or returns an active revocable trip safety share link for a participant of an accepted ride match.
    /// </summary>
    [HttpPost("{id:guid}/share-link")]
    [EnableRateLimiting("write")]
    [Produces("application/json")]
    [ProducesResponseType(typeof(TripShareLinkModel), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
    public async Task<ActionResult<TripShareLinkModel>> CreateShareLink(
        Guid id,
        CancellationToken cancellationToken = default)
    {
        var result = await _tripShareService.CreateOrGetShareLinkAsync(
            id,
            User.GetUserId()!.Value,
            cancellationToken);
        return this.ToActionResult(result);
    }

    /// <summary>
    /// Immediately revokes the authenticated participant's active trip safety share link for a ride match.
    /// </summary>
    [HttpDelete("{id:guid}/share-link")]
    [Produces("application/json")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> RevokeShareLink(
        Guid id,
        CancellationToken cancellationToken = default)
    {
        var result = await _tripShareService.RevokeShareLinkAsync(
            id,
            User.GetUserId()!.Value,
            cancellationToken);
        return this.ToNoContentActionResult(result);
    }
}
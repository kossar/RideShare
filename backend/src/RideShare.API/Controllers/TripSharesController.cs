using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RideShare.API.Configuration;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Transport;
using RideShare.Application.Services;

namespace RideShare.API.Controllers;

/// <summary>
/// Public read-only controller for revocable trip safety share links.
/// </summary>
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/[controller]")]
[ApiController]
public class TripSharesController : ControllerBase
{
    private readonly ITripShareService _tripShareService;

    /// <summary>
    /// Initializes a new instance of <see cref="TripSharesController"/>.
    /// </summary>
    public TripSharesController(ITripShareService tripShareService)
    {
        _tripShareService = tripShareService;
    }

    /// <summary>
    /// Gets a sanitized, read-only trip safety summary for an active share token without exposing personal contact PII.
    /// </summary>
    [HttpGet("{token}")]
    [AllowAnonymous]
    [Produces("application/json")]
    [ProducesResponseType(typeof(PublicTripShareModel), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<PublicTripShareModel>> GetByToken(
        string token,
        CancellationToken cancellationToken = default)
    {
        var result = await _tripShareService.GetPublicTripShareAsync(token, cancellationToken);
        return result.Outcome == ServiceOutcome.Success
            ? Ok(result.Data)
            : this.ToProblemActionResult(result);
    }
}
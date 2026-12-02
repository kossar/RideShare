using Asp.Versioning;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RideShare.API.Configuration;
using RideShare.Application.DTOs.Ad;
using RideShare.Application.DTOs.Common;
using RideShare.Application.Services;

namespace RideShare.API.Controllers;

/// <summary>
/// Controller for combined latest transport offers and needs.
/// </summary>
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/[controller]")]
[ApiController]
[Authorize(AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme)]
public class TransportsController : ControllerBase
{
    private readonly ITransportAdService _transportAdService;

    /// <summary>
    /// Initializes a new instance of <see cref="TransportsController"/>.
    /// </summary>
    public TransportsController(ITransportAdService transportAdService)
    {
        _transportAdService = transportAdService;
    }

    /// <summary>
    /// Gets the latest public transport offers and transport needs (count clamped to 1..50).
    /// </summary>
    [HttpGet("Latest")]
    [AllowAnonymous]
    [Produces("application/json")]
    [ProducesResponseType(typeof(List<TransportAdListModel>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IEnumerable<TransportAdListModel>>> GetTransports(
        [FromQuery] int count = PaginationParams.DefaultLatestCount,
        CancellationToken cancellationToken = default)
    {
        var ads = await _transportAdService.GetLatestAdsAsync(count, User.GetUserId(), cancellationToken);
        return Ok(ads);
    }
}
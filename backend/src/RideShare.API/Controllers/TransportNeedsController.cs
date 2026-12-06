using Asp.Versioning;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RideShare.API.Configuration;
using RideShare.Application.DTOs.Ad;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.TransportNeed;
using RideShare.Application.Services;

namespace RideShare.API.Controllers;

/// <summary>
/// TransportNeeds controller.
/// </summary>
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/[controller]")]
[ApiController]
[Authorize(AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme)]
public class TransportNeedsController : ControllerBase
{
    private readonly ITransportNeedService _transportNeedService;

    /// <summary>
    /// Initializes a new instance of <see cref="TransportNeedsController"/>.
    /// </summary>
    public TransportNeedsController(ITransportNeedService transportNeedService)
    {
        _transportNeedService = transportNeedService;
    }

    /// <summary>
    /// Gets a paginated list of public TransportNeed ads.
    /// </summary>
    [HttpGet]
    [Produces("application/json")]
    [ProducesResponseType(typeof(PagedResult<TransportAdListModel>), StatusCodes.Status200OK)]
    [AllowAnonymous]
    public async Task<ActionResult<PagedResult<TransportAdListModel>>> GetTransportNeeds(
        [FromQuery] int page = PaginationParams.DefaultPage,
        [FromQuery] int pageSize = PaginationParams.DefaultPageSize,
        [FromQuery] AdFilterParams? filter = null,
        CancellationToken cancellationToken = default)
    {
        var ads = await _transportNeedService.GetPublicAdsAsync(User.GetUserId(), page, pageSize, filter, cancellationToken);
        return Ok(ads);
    }

    /// <summary>
    /// Gets a paginated list of TransportNeeds owned by the authenticated user.
    /// Supports status: "active" (default), "past", or "all".
    /// </summary>
    [HttpGet("mine")]
    [Produces("application/json")]
    [ProducesResponseType(typeof(PagedResult<TransportAdListModel>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(void), StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<PagedResult<TransportAdListModel>>> GetMyTransportNeeds(
        [FromQuery] int page = PaginationParams.DefaultPage,
        [FromQuery] int pageSize = PaginationParams.DefaultPageSize,
        [FromQuery] string? status = null,
        CancellationToken cancellationToken = default)
    {
        var ads = await _transportNeedService.GetUserAdsAsync(User.GetUserId()!.Value, page, pageSize, status, cancellationToken);
        return Ok(ads);
    }

    /// <summary>
    /// Gets a TransportNeed by ID (requires authentication to view poster contact details).
    /// </summary>
    [HttpGet("{id}")]
    [Produces("application/json")]
    [ProducesResponseType(typeof(TransportNeedModel), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(void), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(Message), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<TransportNeedModel>> GetTransportNeed(Guid id, CancellationToken cancellationToken)
    {
        var transportNeed = await _transportNeedService.GetByIdAsync(id, User.GetUserId()!.Value, cancellationToken);
        if (transportNeed == null)
        {
            return NotFound(new Message("Cannot find this id: " + id));
        }

        return transportNeed;
    }

    /// <summary>
    /// Updates a TransportNeed owned by the current user.
    /// </summary>
    [HttpPut("{id}")]
    [Consumes("application/json")]
    [Produces("application/json")]
    [ProducesResponseType(typeof(void), StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(Message), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(Message), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(void), StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> PutTransportNeed(Guid id, TransportNeedModel transportNeed, CancellationToken cancellationToken)
    {
        if (id != transportNeed.Id)
        {
            return BadRequest(new Message("Cannot update. Id: " + id + " not found."));
        }

        var updated = await _transportNeedService.UpdateAsync(id, transportNeed, User.GetUserId()!.Value, cancellationToken);
        if (!updated)
        {
            return NotFound(new Message("Cannot update. Cannot find id: " + id));
        }

        return NoContent();
    }

    /// <summary>
    /// Creates a new TransportNeed.
    /// </summary>
    [HttpPost]
    [Consumes("application/json")]
    [Produces("application/json")]
    [ProducesResponseType(typeof(TransportNeedModel), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(Message), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(void), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<TransportNeedModel>> PostTransportNeed(CreateUpdateTransportNeedModel transportNeed, CancellationToken cancellationToken)
    {
        var created = await _transportNeedService.CreateAsync(transportNeed, User.GetUserId()!.Value, cancellationToken);
        if (created == null)
        {
            return NotFound(new Message("Referenced location was not found."));
        }

        return CreatedAtAction(nameof(GetTransportNeed), new { id = created.Id }, created);
    }

    /// <summary>
    /// Deletes a TransportNeed owned by the current user.
    /// </summary>
    [HttpDelete("{id}")]
    [ProducesResponseType(typeof(void), StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(Message), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(void), StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> DeleteTransportNeed(Guid id, CancellationToken cancellationToken)
    {
        var deleted = await _transportNeedService.DeleteAsync(id, User.GetUserId()!.Value, cancellationToken);
        if (!deleted)
        {
            return NotFound(new Message("Cant delete. Cannot find id: " + id));
        }

        return NoContent();
    }
}
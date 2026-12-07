using Asp.Versioning;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RideShare.API.Configuration;
using RideShare.Application.DTOs.Alert;
using RideShare.Application.DTOs.Common;
using RideShare.Application.Services;

namespace RideShare.API.Controllers;

/// <summary>
/// Controller for user-saved route alerts.
/// </summary>
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/[controller]")]
[ApiController]
[Authorize(AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme)]
public class AlertsController : ControllerBase
{
    private readonly ISavedAlertService _savedAlertService;

    /// <summary>
    /// Initializes a new instance of <see cref="AlertsController"/>.
    /// </summary>
    public AlertsController(ISavedAlertService savedAlertService)
    {
        _savedAlertService = savedAlertService;
    }

    /// <summary>
    /// Gets a paginated list of saved route alerts owned by the authenticated user.
    /// </summary>
    [HttpGet]
    [Produces("application/json")]
    [ProducesResponseType(typeof(PagedResult<SavedAlertModel>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<PagedResult<SavedAlertModel>>> GetAlerts(
        [FromQuery] int page = PaginationParams.DefaultPage,
        [FromQuery] int pageSize = PaginationParams.DefaultPageSize,
        CancellationToken cancellationToken = default)
    {
        var alerts = await _savedAlertService.GetAllByUserAsync(
            User.GetUserId()!.Value,
            page,
            pageSize,
            cancellationToken);
        return Ok(alerts);
    }

    /// <summary>
    /// Gets a single saved route alert owned by the authenticated user.
    /// </summary>
    [HttpGet("{id:guid}")]
    [Produces("application/json")]
    [ProducesResponseType(typeof(SavedAlertModel), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(Message), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<SavedAlertModel>> GetAlert(
        Guid id,
        CancellationToken cancellationToken = default)
    {
        var alert = await _savedAlertService.GetByIdAsync(id, User.GetUserId()!.Value, cancellationToken);
        if (alert == null)
        {
            return NotFound(new Message("Cannot find this id: " + id));
        }

        return Ok(alert);
    }

    /// <summary>
    /// Creates a new saved route alert for the authenticated user.
    /// </summary>
    [HttpPost]
    [Consumes("application/json")]
    [Produces("application/json")]
    [ProducesResponseType(typeof(SavedAlertModel), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<SavedAlertModel>> PostAlert(
        [FromBody] CreateSavedAlertRequest request,
        CancellationToken cancellationToken = default)
    {
        var result = await _savedAlertService.CreateAsync(request, User.GetUserId()!.Value, cancellationToken);
        if (result.Outcome != ServiceOutcome.Success || result.Data == null)
        {
            return BadRequest(new Message(result.ErrorMessage ?? "Unable to create alert."));
        }

        return CreatedAtAction(nameof(GetAlert), new { id = result.Data.Id }, result.Data);
    }

    /// <summary>
    /// Deletes a saved route alert owned by the authenticated user.
    /// </summary>
    [HttpDelete("{id:guid}")]
    [ProducesResponseType(typeof(void), StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(Message), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> DeleteAlert(
        Guid id,
        CancellationToken cancellationToken = default)
    {
        var deleted = await _savedAlertService.DeleteAsync(id, User.GetUserId()!.Value, cancellationToken);
        if (!deleted)
        {
            return NotFound(new Message("Cannot delete. Cannot find id: " + id));
        }

        return NoContent();
    }
}
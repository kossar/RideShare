using Asp.Versioning;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using RideShare.API.Configuration;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Location;
using RideShare.Application.Interfaces;
using RideShare.Application.Services;

namespace RideShare.API.Controllers;

/// <summary>
/// Locations controller for Create, Read, Update, Delete, and Geocoding operations.
/// </summary>
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/[controller]")]
[ApiController]
[Authorize(AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme)]
public class LocationsController : ControllerBase
{
    private readonly ILocationService _locationService;
    private readonly IGeocodingService _geocodingService;

    /// <summary>
    /// Initializes a new instance of <see cref="LocationsController"/>.
    /// </summary>
    public LocationsController(ILocationService locationService, IGeocodingService geocodingService)
    {
        _locationService = locationService;
        _geocodingService = geocodingService;
    }

    /// <summary>
    /// Searches geocoded address and city suggestions for autocomplete.
    /// </summary>
    [HttpGet("geocode")]
    [EnableRateLimiting("geocode")]
    [Produces("application/json")]
    [ProducesResponseType(typeof(IReadOnlyList<GeocodeSuggestionModel>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
    public async Task<ActionResult<IReadOnlyList<GeocodeSuggestionModel>>> Geocode(
        [FromQuery] string? q,
        [FromQuery] int limit = 5,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(q))
        {
            return Ok(Array.Empty<GeocodeSuggestionModel>());
        }

        var suggestions = await _geocodingService.SearchAsync(q, limit, cancellationToken);
        return Ok(suggestions);
    }

    /// <summary>
    /// Gets a paginated list of locations owned by the current user.
    /// </summary>
    [HttpGet]
    [Produces("application/json")]
    [ProducesResponseType(typeof(PagedResult<CreateUpdateLocationModel>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<PagedResult<CreateUpdateLocationModel>>> GetLocations(
        [FromQuery] int page = PaginationParams.DefaultPage,
        [FromQuery] int pageSize = PaginationParams.DefaultPageSize,
        CancellationToken cancellationToken = default)
    {
        var locations = await _locationService.GetAllByUserAsync(User.GetUserId()!.Value, page, pageSize, cancellationToken);
        return Ok(locations);
    }

    /// <summary>
    /// Gets one location owned by the current user.
    /// </summary>
    [HttpGet("{id:guid}")]
    [Produces("application/json")]
    [ProducesResponseType(typeof(CreateUpdateLocationModel), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<CreateUpdateLocationModel>> GetLocation(Guid id, CancellationToken cancellationToken)
    {
        var location = await _locationService.GetByIdAsync(id, User.GetUserId()!.Value, cancellationToken);
        if (location == null)
        {
            return this.ProblemResponse(StatusCodes.Status404NotFound, "Cannot find this id: " + id);
        }

        return location;
    }

    /// <summary>
    /// Updates a location owned by the current user.
    /// </summary>
    [HttpPut("{id:guid}")]
    [Consumes("application/json")]
    [Produces("application/json")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> PutLocation(Guid id, CreateUpdateLocationModel createUpdateLocation, CancellationToken cancellationToken)
    {
        if (createUpdateLocation.Id.HasValue && createUpdateLocation.Id.Value != id)
        {
            return this.ValidationProblemResponse(
                "Route ID does not match payload ID.",
                field: "id",
                errorCode: ApiErrorCodes.RouteBodyIdMismatch);
        }

        var updated = await _locationService.UpdateAsync(id, createUpdateLocation, User.GetUserId()!.Value, cancellationToken);
        if (!updated)
        {
            return this.ProblemResponse(StatusCodes.Status404NotFound, "Cannot update. Cannot find id: " + id);
        }

        return NoContent();
    }

    /// <summary>
    /// Creates a new location.
    /// </summary>
    [HttpPost]
    [Idempotent]
    [Consumes("application/json")]
    [Produces("application/json")]
    [ProducesResponseType(typeof(CreateUpdateLocationModel), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<CreateUpdateLocationModel>> PostLocation(CreateUpdateLocationModel createUpdateLocation, CancellationToken cancellationToken)
    {
        var created = await _locationService.CreateAsync(createUpdateLocation, User.GetUserId()!.Value, cancellationToken);
        return CreatedAtAction(nameof(GetLocation), new { id = created.Id }, created);
    }

    /// <summary>
    /// Deletes a location owned by the current user.
    /// </summary>
    [HttpDelete("{id:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> DeleteLocation(Guid id, CancellationToken cancellationToken)
    {
        var deleted = await _locationService.DeleteAsync(id, User.GetUserId()!.Value, cancellationToken);
        if (!deleted)
        {
            return this.ProblemResponse(StatusCodes.Status404NotFound, "Cannot delete. Cannot find id: " + id);
        }

        return NoContent();
    }
}
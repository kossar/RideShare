using Asp.Versioning;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RideShare.API.Configuration;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Vehicle;
using RideShare.Application.Services;

namespace RideShare.API.Controllers;

/// <summary>
/// Vehicle API controller.
/// </summary>
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/[controller]")]
[ApiController]
[Authorize(AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme)]
public class VehiclesController : ControllerBase
{
    private readonly IVehicleService _vehicleService;

    /// <summary>
    /// Initializes a new instance of <see cref="VehiclesController"/>.
    /// </summary>
    public VehiclesController(IVehicleService vehicleService)
    {
        _vehicleService = vehicleService;
    }

    /// <summary>
    /// Gets a paginated list of vehicles owned by the current user.
    /// </summary>
    [HttpGet]
    [Produces("application/json")]
    [ProducesResponseType(typeof(PagedResult<VehicleModel>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<PagedResult<VehicleModel>>> GetVehicles(
        [FromQuery] int page = PaginationParams.DefaultPage,
        [FromQuery] int pageSize = PaginationParams.DefaultPageSize,
        CancellationToken cancellationToken = default)
    {
        var vehicles = await _vehicleService.GetAllByUserAsync(User.GetUserId()!.Value, page, pageSize, cancellationToken);
        return Ok(vehicles);
    }

    /// <summary>
    /// Gets a vehicle by ID owned by the current user.
    /// </summary>
    [HttpGet("{id:guid}")]
    [Produces("application/json")]
    [ProducesResponseType(typeof(VehicleModel), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<VehicleModel>> GetVehicle(Guid id, CancellationToken cancellationToken)
    {
        var vehicle = await _vehicleService.GetByIdAsync(id, User.GetUserId()!.Value, cancellationToken);
        if (vehicle == null)
        {
            return this.ProblemResponse(StatusCodes.Status404NotFound, "Cannot find this id: " + id);
        }

        return vehicle;
    }

    /// <summary>
    /// Updates a vehicle owned by the current user.
    /// </summary>
    [HttpPut("{id:guid}")]
    [Consumes("application/json")]
    [Produces("application/json")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> PutVehicle(Guid id, UpdateVehicleRequest vehicle, CancellationToken cancellationToken)
    {
        if (vehicle.Id.HasValue && vehicle.Id.Value != id)
        {
            return this.ValidationProblemResponse(
                "Route ID does not match payload ID.",
                field: "id",
                errorCode: ApiErrorCodes.RouteBodyIdMismatch);
        }

        var updated = await _vehicleService.UpdateAsync(id, vehicle, User.GetUserId()!.Value, cancellationToken);
        if (!updated)
        {
            return this.ProblemResponse(StatusCodes.Status404NotFound, "Cannot update. Cannot find id: " + id);
        }

        return NoContent();
    }

    /// <summary>
    /// Creates a new vehicle.
    /// </summary>
    [HttpPost]
    [Idempotent]
    [Consumes("application/json")]
    [Produces("application/json")]
    [ProducesResponseType(typeof(VehicleModel), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<VehicleModel>> PostVehicle([FromBody] CreateUpdateVehicleModel createUpdateVehicle, CancellationToken cancellationToken)
    {
        var created = await _vehicleService.CreateAsync(createUpdateVehicle, User.GetUserId()!.Value, cancellationToken);
        return CreatedAtAction(nameof(GetVehicle), new { id = created.Id }, created);
    }

    /// <summary>
    /// Deletes a vehicle owned by the current user.
    /// </summary>
    [HttpDelete("{id:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> DeleteVehicle(Guid id, CancellationToken cancellationToken)
    {
        var deleted = await _vehicleService.DeleteAsync(id, User.GetUserId()!.Value, cancellationToken);
        if (deleted == null)
        {
            return this.ProblemResponse(StatusCodes.Status404NotFound, "Cannot delete. Cannot find id: " + id);
        }

        return NoContent();
    }
}
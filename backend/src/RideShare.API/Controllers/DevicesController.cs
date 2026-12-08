using Asp.Versioning;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RideShare.API.Configuration;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Device;
using RideShare.Application.Services;

namespace RideShare.API.Controllers;

/// <summary>
/// Controller for registering and unregistering user push notification devices.
/// </summary>
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/[controller]")]
[ApiController]
[Authorize(AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme)]
public class DevicesController : ControllerBase
{
    private readonly IDeviceService _deviceService;

    /// <summary>
    /// Initializes a new instance of <see cref="DevicesController"/>.
    /// </summary>
    public DevicesController(IDeviceService deviceService)
    {
        _deviceService = deviceService;
    }

    /// <summary>
    /// Gets a paginated list of push devices registered to the authenticated user.
    /// </summary>
    [HttpGet]
    [Produces("application/json")]
    [ProducesResponseType(typeof(PagedResult<UserDeviceModel>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<PagedResult<UserDeviceModel>>> GetDevices(
        [FromQuery] int page = PaginationParams.DefaultPage,
        [FromQuery] int pageSize = PaginationParams.DefaultPageSize,
        CancellationToken cancellationToken = default)
    {
        var result = await _deviceService.GetForUserAsync(User.GetUserId()!.Value, page, pageSize, cancellationToken);
        return Ok(result);
    }

    /// <summary>
    /// Registers or refreshes a push notification device token for the authenticated user.
    /// </summary>
    [HttpPost]
    [Consumes("application/json")]
    [Produces("application/json")]
    [ProducesResponseType(typeof(UserDeviceModel), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<UserDeviceModel>> RegisterDevice(
        [FromBody] RegisterDeviceRequest request,
        CancellationToken cancellationToken = default)
    {
        var device = await _deviceService.RegisterAsync(User.GetUserId()!.Value, request, cancellationToken);
        return Ok(device);
    }

    /// <summary>
    /// Unregisters a push device by push token for the authenticated user.
    /// </summary>
    [HttpDelete]
    [Produces("application/json")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(Message), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(Message), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> UnregisterDeviceByToken(
        [FromQuery] string? pushToken,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(pushToken))
        {
            return BadRequest(new Message("pushToken is required."));
        }

        var result = await _deviceService.UnregisterByTokenAsync(pushToken, User.GetUserId()!.Value, cancellationToken);
        return result.Outcome switch
        {
            ServiceOutcome.Success => NoContent(),
            ServiceOutcome.NotFound => NotFound(new Message(result.ErrorMessage ?? "Device not found.")),
            _ => StatusCode(StatusCodes.Status500InternalServerError, new Message("Unexpected error."))
        };
    }

    /// <summary>
    /// Unregisters a push device by ID owned by the authenticated user.
    /// </summary>
    [HttpDelete("{id:guid}")]
    [Produces("application/json")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(Message), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(Message), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> UnregisterDeviceById(
        Guid id,
        CancellationToken cancellationToken = default)
    {
        var result = await _deviceService.UnregisterByIdAsync(id, User.GetUserId()!.Value, cancellationToken);
        return result.Outcome switch
        {
            ServiceOutcome.Success => NoContent(),
            ServiceOutcome.Forbidden => StatusCode(StatusCodes.Status403Forbidden, new Message(result.ErrorMessage ?? "Forbidden.")),
            ServiceOutcome.NotFound => NotFound(new Message(result.ErrorMessage ?? "Device not found.")),
            _ => StatusCode(StatusCodes.Status500InternalServerError, new Message("Unexpected error."))
        };
    }
}
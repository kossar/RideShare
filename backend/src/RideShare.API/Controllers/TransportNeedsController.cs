using Asp.Versioning;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.RateLimiting;
using RideShare.API.Configuration;
using RideShare.Application.Common;
using RideShare.Application.DTOs.Ad;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Transport;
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
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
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
    /// Gets a paginated list of TransportNeeds owned by the authenticated user (status: active, past, or all).
    /// </summary>
    [HttpGet("mine")]
    [Produces("application/json")]
    [ProducesResponseType(typeof(PagedResult<TransportAdListModel>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<PagedResult<TransportAdListModel>>> GetMyTransportNeeds(
        [FromQuery] MyAdsQueryParams query,
        CancellationToken cancellationToken = default)
    {
        var ads = await _transportNeedService.GetUserAdsAsync(
            User.GetUserId()!.Value,
            query.Page,
            query.PageSize,
            query.Status,
            cancellationToken);
        return Ok(ads);
    }

    /// <summary>
    /// Gets a TransportNeed by ID (contact PII and match counts are omitted for unauthenticated or non-matched callers).
    /// </summary>
    [HttpGet("{id:guid}")]
    [AllowAnonymous]
    [Produces("application/json")]
    [ProducesResponseType(typeof(TransportNeedModel), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<TransportNeedModel>> GetTransportNeed(Guid id, CancellationToken cancellationToken)
    {
        var result = await _transportNeedService.GetByIdAsync(id, User.GetUserId(), cancellationToken);
        return this.ToActionResult(result);
    }

    /// <summary>
    /// Updates a TransportNeed owned by the current user.
    /// </summary>
    [HttpPut("{id:guid}")]
    [Consumes("application/json")]
    [Produces("application/json")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> PutTransportNeed(Guid id, UpdateTransportNeedRequest transportNeed, CancellationToken cancellationToken)
    {
        var result = await _transportNeedService.UpdateAsync(id, transportNeed, User.GetUserId()!.Value, cancellationToken);
        return this.ToNoContentActionResult(result);
    }

    /// <summary>
    /// Creates a new TransportNeed.
    /// </summary>
    [HttpPost]
    [Idempotent]
    [EnableRateLimiting("write")]
    [Consumes("application/json")]
    [Produces("application/json")]
    [ProducesResponseType(typeof(TransportNeedModel), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
    public async Task<ActionResult<TransportNeedModel>> PostTransportNeed(CreateUpdateTransportNeedModel transportNeed, CancellationToken cancellationToken)
    {
        var result = await _transportNeedService.CreateResultAsync(transportNeed, User.GetUserId()!.Value, cancellationToken);
        return this.ToCreatedActionResult(result, nameof(GetTransportNeed), created => new { id = created.Id });
    }

    /// <summary>
    /// Clones an owned TransportNeed into a new future active listing without mutating the source ad.
    /// </summary>
    [HttpPost("{id:guid}/clone")]
    [Idempotent]
    [EnableRateLimiting("write")]
    [Consumes("application/json")]
    [Produces("application/json")]
    [ProducesResponseType(typeof(TransportNeedModel), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
    public async Task<ActionResult<TransportNeedModel>> CloneTransportNeed(
        Guid id,
        [FromBody] CloneTransportAdRequest request,
        CancellationToken cancellationToken = default)
    {
        var result = await _transportNeedService.CloneAsync(id, request, User.GetUserId()!.Value, cancellationToken);
        return this.ToCreatedActionResult(result, nameof(GetTransportNeed), created => new { id = created.Id });
    }

    /// <summary>
    /// Deletes a TransportNeed owned by the current user.
    /// </summary>
    [HttpDelete("{id:guid}")]
    [Produces("application/json")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> DeleteTransportNeed(
        Guid id,
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] CancelTransportRequest? request = null,
        CancellationToken cancellationToken = default)
    {
        var result = await _transportNeedService.DeleteAsync(id, User.GetUserId()!.Value, request, cancellationToken);
        return this.ToNoContentActionResult(result);
    }

    /// <summary>
    /// Soft-deletes all future TransportNeed occurrences in a recurring schedule owned by the current user.
    /// </summary>
    [HttpDelete("schedule/{scheduleId:guid}")]
    [Produces("application/json")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> DeleteTransportNeedSchedule(
        Guid scheduleId,
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] CancelTransportRequest? request = null,
        CancellationToken cancellationToken = default)
    {
        var result = await _transportNeedService.DeleteScheduleAsync(scheduleId, User.GetUserId()!.Value, request, cancellationToken);
        return this.ToNoContentActionResult(result);
    }
}
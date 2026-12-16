using Asp.Versioning;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RideShare.API.Configuration;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Transport;
using RideShare.Application.Services;

namespace RideShare.API.Controllers;

/// <summary>
/// Controller for the authenticated user's ride schedule and pending action counts.
/// </summary>
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/Transports/schedule")]
[Tags("Transports")]
[ApiController]
[Authorize(AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme)]
public class TransportScheduleController : ControllerBase
{
    private readonly IRideScheduleQueryService _rideScheduleQueryService;

    /// <summary>
    /// Initializes a new instance of <see cref="TransportScheduleController"/>.
    /// </summary>
    public TransportScheduleController(IRideScheduleQueryService rideScheduleQueryService)
    {
        _rideScheduleQueryService = rideScheduleQueryService;
    }

    /// <summary>
    /// Gets a paginated view of the authenticated user's schedule (own open listings and matched rides; supports optional timeframe, role, status, needsReview, and needsAction filters).
    /// </summary>
    [HttpGet]
    [Produces("application/json")]
    [ProducesResponseType(typeof(PagedResult<ScheduleItemModel>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    public Task<ActionResult<PagedResult<ScheduleItemModel>>> GetSchedule(
        [FromQuery] ScheduleQueryParams query,
        CancellationToken cancellationToken = default) =>
        ExecuteScheduleQueryAsync(query, cancellationToken);

    /// <summary>
    /// Gets a paginated view of the authenticated user's schedule (supports optional timeframe, role, status, needsReview, and needsAction filters).
    /// </summary>
    [HttpGet("paged")]
    [Produces("application/json")]
    [ProducesResponseType(typeof(PagedResult<ScheduleItemModel>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    public Task<ActionResult<PagedResult<ScheduleItemModel>>> GetSchedulePaged(
        [FromQuery] ScheduleQueryParams query,
        CancellationToken cancellationToken = default) =>
        ExecuteScheduleQueryAsync(query, cancellationToken);

    /// <summary>
    /// Gets the count of upcoming schedule requests awaiting the authenticated user's decision (optionally filtered by role).
    /// </summary>
    [HttpGet("needs-action-count")]
    [Produces("application/json")]
    [ProducesResponseType(typeof(ScheduleNeedsActionCountModel), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<ScheduleNeedsActionCountModel>> GetScheduleNeedsActionCount(
        [FromQuery] ScheduleNeedsActionCountQuery query,
        CancellationToken cancellationToken = default)
    {
        var result = await _rideScheduleQueryService.GetScheduleNeedsActionCountAsync(
            User.GetUserId()!.Value,
            query.ParseRole(),
            cancellationToken);
        return Ok(result);
    }

    private async Task<ActionResult<PagedResult<ScheduleItemModel>>> ExecuteScheduleQueryAsync(
        ScheduleQueryParams query,
        CancellationToken cancellationToken)
    {
        var items = await _rideScheduleQueryService.GetSchedulePagedAsync(
            User.GetUserId()!.Value,
            query.Page,
            query.PageSize,
            query.IncludePast,
            query.ParseTimeframe(),
            query.ParseStatus(),
            query.NeedsReview,
            query.ParseRole(),
            query.NeedsAction,
            cancellationToken);
        return Ok(items);
    }
}
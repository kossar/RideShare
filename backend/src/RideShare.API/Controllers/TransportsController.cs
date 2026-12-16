using Asp.Versioning;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.RateLimiting;
using RideShare.API.Configuration;
using RideShare.Application.DTOs.Ad;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Transport;
using RideShare.Application.Services;

namespace RideShare.API.Controllers;

/// <summary>
/// Controller for combined latest ads and ride-matching lifecycle operations.
/// </summary>
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/[controller]")]
[ApiController]
[Authorize(AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme)]
public class TransportsController : ControllerBase
{
    private readonly ITransportAdService _transportAdService;
    private readonly IRideMatchingService _rideMatchingService;
    private readonly IRideLifecycleService _rideLifecycleService;
    private readonly IRideScheduleQueryService _rideScheduleQueryService;

    /// <summary>
    /// Initializes a new instance of <see cref="TransportsController"/>.
    /// </summary>
    public TransportsController(
        ITransportAdService transportAdService,
        IRideMatchingService rideMatchingService,
        IRideLifecycleService rideLifecycleService,
        IRideScheduleQueryService rideScheduleQueryService)
    {
        _transportAdService = transportAdService;
        _rideMatchingService = rideMatchingService;
        _rideLifecycleService = rideLifecycleService;
        _rideScheduleQueryService = rideScheduleQueryService;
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

    /// <summary>
    /// Gets up to 3 top repeated route corridors derived from the authenticated user's past listings and completed rides.
    /// </summary>
    [HttpGet("frequent-routes")]
    [Produces("application/json")]
    [ProducesResponseType(typeof(List<FrequentRouteModel>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<List<FrequentRouteModel>>> GetFrequentRoutes(
        CancellationToken cancellationToken = default)
    {
        var routes = await _rideScheduleQueryService.GetFrequentRoutesAsync(
            User.GetUserId()!.Value,
            maxCount: 3,
            cancellationToken);
        return Ok(routes);
    }

    /// <summary>
    /// Gets paginated active opposite-side ride listings compatible with a given Need or Offer (matching route, +/-12h window, and capacity).
    /// </summary>
    [HttpGet("suggestions")]
    [Produces("application/json")]
    [ProducesResponseType(typeof(PagedResult<TransportAdListModel>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<PagedResult<TransportAdListModel>>> GetSuggestions(
        [FromQuery] TransportSuggestionsQuery query,
        CancellationToken cancellationToken = default)
    {
        var result = await _rideScheduleQueryService.GetSuggestionsAsync(
            query.ParseAdType(),
            query.AdId,
            User.GetUserId()!.Value,
            query.Page,
            query.PageSize,
            cancellationToken);
        return this.ToActionResult(result);
    }

    /// <summary>
    /// Driver submits a ride offer for a passenger's TransportNeed listing.
    /// </summary>
    [HttpPost("offer-for-need/{needId:guid}")]
    [Idempotent]
    [EnableRateLimiting("write")]
    [Consumes("application/json")]
    [Produces("application/json")]
    [ProducesResponseType(typeof(TransportMatchModel), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
    public async Task<ActionResult<TransportMatchModel>> OfferForNeed(
        Guid needId,
        [FromBody] OfferForNeedRequest request,
        CancellationToken cancellationToken = default)
    {
        var result = await _rideMatchingService.OfferForNeedAsync(needId, request, User.GetUserId()!.Value, cancellationToken);
        return this.ToCreatedActionResult(result);
    }

    /// <summary>
    /// Passenger requests seats on a driver's TransportOffer listing.
    /// </summary>
    [HttpPost("request-for-offer/{offerId:guid}")]
    [Idempotent]
    [EnableRateLimiting("write")]
    [Consumes("application/json")]
    [Produces("application/json")]
    [ProducesResponseType(typeof(TransportMatchModel), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
    public async Task<ActionResult<TransportMatchModel>> RequestForOffer(
        Guid offerId,
        [FromBody] RequestForOfferRequest request,
        CancellationToken cancellationToken = default)
    {
        var result = await _rideMatchingService.RequestForOfferAsync(offerId, request, User.GetUserId()!.Value, cancellationToken);
        return this.ToCreatedActionResult(result);
    }

    /// <summary>
    /// Passenger updates a pending (Submitted) seat request in place without cancelling the match or chat thread.
    /// </summary>
    [HttpPut("{id:guid}")]
    [Idempotent]
    [EnableRateLimiting("write")]
    [Consumes("application/json")]
    [Produces("application/json")]
    [ProducesResponseType(typeof(TransportMatchModel), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
    public async Task<ActionResult<TransportMatchModel>> UpdateRequest(
        Guid id,
        [FromBody] UpdateTransportRequest request,
        CancellationToken cancellationToken = default)
    {
        var result = await _rideMatchingService.UpdateRequestAsync(id, request, User.GetUserId()!.Value, cancellationToken);
        return this.ToActionResult(result);
    }

    /// <summary>
    /// Listing owner accepts a submitted ride match.
    /// </summary>
    [HttpPost("{id:guid}/accept")]
    [Idempotent]
    [Produces("application/json")]
    [ProducesResponseType(typeof(TransportMatchModel), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<TransportMatchModel>> Accept(Guid id, CancellationToken cancellationToken = default)
    {
        var result = await _rideLifecycleService.AcceptAsync(id, User.GetUserId()!.Value, cancellationToken);
        return this.ToActionResult(result);
    }

    /// <summary>
    /// Listing owner declines a submitted ride match.
    /// </summary>
    [HttpPost("{id:guid}/decline")]
    [Idempotent]
    [Produces("application/json")]
    [ProducesResponseType(typeof(TransportMatchModel), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<TransportMatchModel>> Decline(Guid id, CancellationToken cancellationToken = default)
    {
        var result = await _rideLifecycleService.DeclineAsync(id, User.GetUserId()!.Value, cancellationToken);
        return this.ToActionResult(result);
    }

    /// <summary>
    /// Submitter or listing owner cancels a submitted or accepted ride match.
    /// </summary>
    [HttpPost("{id:guid}/cancel")]
    [Idempotent]
    [Produces("application/json")]
    [ProducesResponseType(typeof(TransportMatchModel), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<TransportMatchModel>> Cancel(
        Guid id,
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] CancelTransportRequest? request = null,
        CancellationToken cancellationToken = default)
    {
        var result = await _rideLifecycleService.CancelAsync(id, request, User.GetUserId()!.Value, cancellationToken);
        return this.ToActionResult(result);
    }

    /// <summary>
    /// Participant confirms completion of an accepted ride after its departure time has passed.
    /// </summary>
    [HttpPost("{id:guid}/complete")]
    [Idempotent]
    [Produces("application/json")]
    [ProducesResponseType(typeof(TransportMatchModel), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<TransportMatchModel>> Complete(
        Guid id,
        CancellationToken cancellationToken = default)
    {
        var result = await _rideLifecycleService.CompleteAsync(id, User.GetUserId()!.Value, cancellationToken);
        return this.ToActionResult(result);
    }

    /// <summary>
    /// Participant reports a counterpart no-show within the post-departure reporting window.
    /// </summary>
    [HttpPost("{id:guid}/no-show")]
    [Idempotent]
    [Produces("application/json")]
    [ProducesResponseType(typeof(TransportMatchModel), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<TransportMatchModel>> ReportNoShow(
        Guid id,
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] ReportNoShowRequest? request = null,
        CancellationToken cancellationToken = default)
    {
        var result = await _rideLifecycleService.ReportNoShowAsync(id, request, User.GetUserId()!.Value, cancellationToken);
        return this.ToActionResult(result);
    }

    /// <summary>
    /// Reported counterpart disputes a no-show report within 48 hours of submission.
    /// </summary>
    [HttpPost("{id:guid}/dispute-no-show")]
    [Idempotent]
    [Consumes("application/json")]
    [Produces("application/json")]
    [ProducesResponseType(typeof(TransportMatchModel), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<TransportMatchModel>> DisputeNoShow(
        Guid id,
        [FromBody] DisputeNoShowRequest request,
        CancellationToken cancellationToken = default)
    {
        var result = await _rideLifecycleService.DisputeNoShowAsync(id, request, User.GetUserId()!.Value, cancellationToken);
        return this.ToActionResult(result);
    }

    /// <summary>
    /// Driver or passenger updates their ride-day check-in status on an accepted match within the active ride-day window.
    /// </summary>
    [HttpPost("{id:guid}/check-in")]
    [Idempotent]
    [EnableRateLimiting("write")]
    [Consumes("application/json")]
    [Produces("application/json")]
    [ProducesResponseType(typeof(TransportMatchModel), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
    public async Task<ActionResult<TransportMatchModel>> CheckIn(
        Guid id,
        [FromBody] CheckInTransportRequest request,
        CancellationToken cancellationToken = default)
    {
        var result = await _rideLifecycleService.CheckInAsync(id, request, User.GetUserId()!.Value, cancellationToken);
        return this.ToActionResult(result);
    }

    /// <summary>
    /// Gets a single ride match by ID (strictly scoped to the two participants).
    /// </summary>
    [HttpGet("{id:guid}")]
    [Produces("application/json")]
    [ProducesResponseType(typeof(TransportMatchModel), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<TransportMatchModel>> GetById(
        Guid id,
        CancellationToken cancellationToken = default)
    {
        var result = await _rideScheduleQueryService.GetByIdAsync(id, User.GetUserId()!.Value, cancellationToken);
        return this.ToActionResult(result);
    }

    /// <summary>
    /// Lists paginated ride offers submitted for a TransportNeed (all for owner, own only for non-owners; supports optional status filter).
    /// </summary>
    [HttpGet("for-need/{needId:guid}")]
    [Produces("application/json")]
    [ProducesResponseType(typeof(PagedResult<TransportMatchModel>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<PagedResult<TransportMatchModel>>> GetForNeed(
        Guid needId,
        [FromQuery] TransportMatchFilterQuery query,
        CancellationToken cancellationToken = default)
    {
        var result = await _rideScheduleQueryService.GetForNeedAsync(
            needId,
            User.GetUserId()!.Value,
            query.Page,
            query.PageSize,
            query.ParseStatus(),
            cancellationToken);
        return this.ToActionResult(result);
    }

    /// <summary>
    /// Lists paginated seat requests submitted for a TransportOffer (all for owner, own only for non-owners; supports optional status filter).
    /// </summary>
    [HttpGet("for-offer/{offerId:guid}")]
    [Produces("application/json")]
    [ProducesResponseType(typeof(PagedResult<TransportMatchModel>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<PagedResult<TransportMatchModel>>> GetForOffer(
        Guid offerId,
        [FromQuery] TransportMatchFilterQuery query,
        CancellationToken cancellationToken = default)
    {
        var result = await _rideScheduleQueryService.GetForOfferAsync(
            offerId,
            User.GetUserId()!.Value,
            query.Page,
            query.PageSize,
            query.ParseStatus(),
            cancellationToken);
        return this.ToActionResult(result);
    }
}
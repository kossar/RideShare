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
using RideShare.Application.DTOs.TransportOffer;
using RideShare.Application.Services;

namespace RideShare.API.Controllers;

/// <summary>
/// TransportOffers controller.
/// </summary>
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/[controller]")]
[ApiController]
[Authorize(AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme)]
public class TransportOffersController : ControllerBase
{
    private readonly ITransportOfferService _transportOfferService;
    private readonly IChatService _chatService;

    /// <summary>
    /// Initializes a new instance of <see cref="TransportOffersController"/>.
    /// </summary>
    public TransportOffersController(
        ITransportOfferService transportOfferService,
        IChatService chatService)
    {
        _transportOfferService = transportOfferService;
        _chatService = chatService;
    }

    /// <summary>
    /// Gets a paginated list of public TransportOffer ads.
    /// </summary>
    [HttpGet]
    [AllowAnonymous]
    [Produces("application/json")]
    [ProducesResponseType(typeof(PagedResult<TransportAdListModel>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<PagedResult<TransportAdListModel>>> GetTransportOffers(
        [FromQuery] int page = PaginationParams.DefaultPage,
        [FromQuery] int pageSize = PaginationParams.DefaultPageSize,
        [FromQuery] AdFilterParams? filter = null,
        CancellationToken cancellationToken = default)
    {
        var ads = await _transportOfferService.GetPublicAdsAsync(User.GetUserId(), page, pageSize, filter, cancellationToken);
        return Ok(ads);
    }

    /// <summary>
    /// Gets a paginated list of TransportOffers owned by the authenticated user (status: active, past, or all).
    /// </summary>
    [HttpGet("mine")]
    [Produces("application/json")]
    [ProducesResponseType(typeof(PagedResult<TransportAdListModel>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<PagedResult<TransportAdListModel>>> GetMyTransportOffers(
        [FromQuery] MyAdsQueryParams query,
        CancellationToken cancellationToken = default)
    {
        var ads = await _transportOfferService.GetUserAdsAsync(
            User.GetUserId()!.Value,
            query.Page,
            query.PageSize,
            query.Status,
            cancellationToken);
        return Ok(ads);
    }

    /// <summary>
    /// Gets a TransportOffer by ID (contact PII and match counts are omitted for unauthenticated or non-matched callers).
    /// </summary>
    [HttpGet("{id:guid}")]
    [AllowAnonymous]
    [Produces("application/json")]
    [ProducesResponseType(typeof(TransportOfferModel), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<TransportOfferModel>> GetTransportOffer(Guid id, CancellationToken cancellationToken)
    {
        var result = await _transportOfferService.GetByIdAsync(id, User.GetUserId(), cancellationToken);
        return this.ToActionResult(result);
    }

    /// <summary>
    /// Updates a TransportOffer owned by the current user.
    /// </summary>
    [HttpPut("{id:guid}")]
    [Consumes("application/json")]
    [Produces("application/json")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> PutTransportOffer(Guid id, UpdateTransportOfferRequest transportOffer, CancellationToken cancellationToken)
    {
        var result = await _transportOfferService.UpdateAsync(id, transportOffer, User.GetUserId()!.Value, cancellationToken);
        return this.ToNoContentActionResult(result);
    }

    /// <summary>
    /// Creates a new TransportOffer.
    /// </summary>
    [HttpPost]
    [Idempotent]
    [EnableRateLimiting("write")]
    [Consumes("application/json")]
    [Produces("application/json")]
    [ProducesResponseType(typeof(TransportOfferModel), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
    public async Task<ActionResult<TransportOfferModel>> PostTransportOffer(CreateUpdateTransportOfferModel transportOffer, CancellationToken cancellationToken)
    {
        var result = await _transportOfferService.CreateResultAsync(transportOffer, User.GetUserId()!.Value, cancellationToken);
        return this.ToCreatedActionResult(result, nameof(GetTransportOffer), created => new { id = created.Id });
    }

    /// <summary>
    /// Clones an owned TransportOffer into a new future active listing without mutating the source ad.
    /// </summary>
    [HttpPost("{id:guid}/clone")]
    [Idempotent]
    [EnableRateLimiting("write")]
    [Consumes("application/json")]
    [Produces("application/json")]
    [ProducesResponseType(typeof(TransportOfferModel), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
    public async Task<ActionResult<TransportOfferModel>> CloneTransportOffer(
        Guid id,
        [FromBody] CloneTransportAdRequest request,
        CancellationToken cancellationToken = default)
    {
        var result = await _transportOfferService.CloneAsync(id, request, User.GetUserId()!.Value, cancellationToken);
        return this.ToCreatedActionResult(result, nameof(GetTransportOffer), created => new { id = created.Id });
    }

    /// <summary>
    /// Deletes a TransportOffer owned by the current user.
    /// </summary>
    [HttpDelete("{id:guid}")]
    [Produces("application/json")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> DeleteTransportOffer(
        Guid id,
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] CancelTransportRequest? request = null,
        CancellationToken cancellationToken = default)
    {
        var result = await _transportOfferService.DeleteAsync(id, User.GetUserId()!.Value, request, cancellationToken);
        return this.ToNoContentActionResult(result);
    }

    /// <summary>
    /// Soft-deletes all future TransportOffer occurrences in a recurring schedule owned by the current user.
    /// </summary>
    [HttpDelete("schedule/{scheduleId:guid}")]
    [Produces("application/json")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> DeleteTransportOfferSchedule(
        Guid scheduleId,
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] CancelTransportRequest? request = null,
        CancellationToken cancellationToken = default)
    {
        var result = await _transportOfferService.DeleteScheduleAsync(scheduleId, User.GetUserId()!.Value, request, cancellationToken);
        return this.ToNoContentActionResult(result);
    }

    /// <summary>
    /// Broadcasts a single chat message from the offer owner to every accepted passenger on the TransportOffer.
    /// </summary>
    [HttpPost("{offerId:guid}/broadcast")]
    [Idempotent]
    [EnableRateLimiting("chat")]
    [Consumes("application/json")]
    [Produces("application/json")]
    [ProducesResponseType(typeof(BroadcastOfferMessageResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
    public async Task<ActionResult<BroadcastOfferMessageResponse>> BroadcastMessage(
        Guid offerId,
        [FromBody] SendChatMessageRequest request,
        CancellationToken cancellationToken = default)
    {
        var result = await _chatService.BroadcastToOfferAsync(
            offerId,
            request,
            User.GetUserId()!.Value,
            cancellationToken);
        return this.ToActionResult(result);
    }

    /// <summary>
    /// Updates the driver's latest-only live location for an active offer with at least one accepted passenger.
    /// </summary>
    [HttpPost("{id:guid}/live-location")]
    [EnableRateLimiting("live-location")]
    [Consumes("application/json")]
    [Produces("application/json")]
    [ProducesResponseType(typeof(LiveLocationModel), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
    public async Task<ActionResult<LiveLocationModel>> UpdateLiveLocation(
        Guid id,
        [FromBody] UpdateLiveLocationRequest request,
        CancellationToken cancellationToken = default)
    {
        var result = await _transportOfferService.UpdateLiveLocationAsync(
            id,
            request,
            User.GetUserId()!.Value,
            cancellationToken);
        return this.ToActionResult(result);
    }

    /// <summary>
    /// Stops live location sharing for an active offer owned by the driver and clears stored coordinates.
    /// </summary>
    [HttpDelete("{id:guid}/live-location")]
    [EnableRateLimiting("live-location")]
    [Produces("application/json")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> StopLiveLocation(
        Guid id,
        CancellationToken cancellationToken = default)
    {
        var result = await _transportOfferService.StopLiveLocationAsync(
            id,
            User.GetUserId()!.Value,
            cancellationToken);
        return this.ToNoContentActionResult(result);
    }

    /// <summary>
    /// Joins the seat-opening waitlist for a full (or insufficient-seat) future TransportOffer.
    /// </summary>
    [HttpPost("{id:guid}/waitlist")]
    [Idempotent]
    [EnableRateLimiting("write")]
    [Produces("application/json")]
    [ProducesResponseType(typeof(OfferWaitlistEntryModel), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
    public async Task<ActionResult<OfferWaitlistEntryModel>> JoinWaitlist(
        Guid id,
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] JoinOfferWaitlistRequest? request = null,
        CancellationToken cancellationToken = default)
    {
        var result = await _transportOfferService.JoinWaitlistAsync(
            id,
            request,
            User.GetUserId()!.Value,
            cancellationToken);
        return this.ToCreatedActionResult(result);
    }

    /// <summary>
    /// Removes the authenticated user from the seat-opening waitlist for a TransportOffer.
    /// </summary>
    [HttpDelete("{id:guid}/waitlist")]
    [Idempotent]
    [EnableRateLimiting("write")]
    [Produces("application/json")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> LeaveWaitlist(
        Guid id,
        CancellationToken cancellationToken = default)
    {
        var result = await _transportOfferService.LeaveWaitlistAsync(
            id,
            User.GetUserId()!.Value,
            cancellationToken);
        return this.ToNoContentActionResult(result);
    }
}
using Asp.Versioning;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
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
        [FromQuery] int page = PaginationParams.DefaultPage,
        [FromQuery] int pageSize = PaginationParams.DefaultPageSize,
        [FromQuery][OpenApiStringEnum("active", "past", "all")] string? status = null,
        CancellationToken cancellationToken = default)
    {
        if (!string.IsNullOrWhiteSpace(status) && !AdFilterParams.IsValidMyAdStatus(status))
        {
            return this.ValidationProblemResponse(
                "Status must be one of: active, past, all.",
                field: "status",
                errorCode: ApiErrorCodes.ValidationFailed);
        }

        var ads = await _transportOfferService.GetUserAdsAsync(User.GetUserId()!.Value, page, pageSize, status, cancellationToken);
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
        var transportOffer = await _transportOfferService.GetByIdAsync(id, User.GetUserId(), cancellationToken);
        if (transportOffer == null)
        {
            return this.ProblemResponse(StatusCodes.Status404NotFound, "Cannot find this id: " + id);
        }

        return transportOffer;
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
        if (transportOffer.Id.HasValue && transportOffer.Id.Value != id)
        {
            return this.ValidationProblemResponse(
                "Route ID does not match payload ID.",
                field: "id",
                errorCode: ApiErrorCodes.RouteBodyIdMismatch);
        }

        var result = await _transportOfferService.UpdateAsync(id, transportOffer, User.GetUserId()!.Value, cancellationToken);
        return result.Outcome == ServiceOutcome.Success
            ? NoContent()
            : this.ToProblemActionResult(result);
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
        if (result.Outcome != ServiceOutcome.Success || result.Data == null)
        {
            return this.ToProblemActionResult(result);
        }

        return CreatedAtAction(nameof(GetTransportOffer), new { id = result.Data.Id }, result.Data);
    }

    /// <summary>
    /// Deletes a TransportOffer owned by the current user.
    /// </summary>
    [HttpDelete("{id:guid}")]
    [Produces("application/json")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> DeleteTransportOffer(Guid id, CancellationToken cancellationToken)
    {
        var result = await _transportOfferService.DeleteAsync(id, User.GetUserId()!.Value, cancellationToken);
        return result.Outcome == ServiceOutcome.Success
            ? NoContent()
            : this.ToProblemActionResult(result);
    }

    /// <summary>
    /// Soft-deletes all future TransportOffer occurrences in a recurring schedule owned by the current user.
    /// </summary>
    [HttpDelete("schedule/{scheduleId:guid}")]
    [Produces("application/json")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> DeleteTransportOfferSchedule(Guid scheduleId, CancellationToken cancellationToken)
    {
        var deleted = await _transportOfferService.DeleteScheduleAsync(scheduleId, User.GetUserId()!.Value, cancellationToken);
        if (!deleted)
        {
            return this.ProblemResponse(StatusCodes.Status404NotFound, "Cannot delete. Cannot find future occurrences for schedule id: " + scheduleId);
        }

        return NoContent();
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
        return result.Outcome == ServiceOutcome.Success
            ? Ok(result.Data)
            : this.ToProblemActionResult(result);
    }
}
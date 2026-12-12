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
using RideShare.Application.Helpers;
using RideShare.Application.Services;
using RideShare.Domain.Enums;

namespace RideShare.API.Controllers;

/// <summary>
/// Controller for combined latest ads and ride-matching workflow.
/// </summary>
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/[controller]")]
[ApiController]
[Authorize(AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme)]
public class TransportsController : ControllerBase
{
    private readonly ITransportAdService _transportAdService;
    private readonly ITransportService _transportService;
    private readonly IChatService _chatService;
    private readonly ITripShareService _tripShareService;
    private readonly IConfiguration _configuration;

    /// <summary>
    /// Initializes a new instance of <see cref="TransportsController"/>.
    /// </summary>
    public TransportsController(
        ITransportAdService transportAdService,
        ITransportService transportService,
        IChatService chatService,
        ITripShareService tripShareService,
        IConfiguration configuration)
    {
        _transportAdService = transportAdService;
        _transportService = transportService;
        _chatService = chatService;
        _tripShareService = tripShareService;
        _configuration = configuration;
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
    /// Gets paginated active opposite-side ride listings compatible with a given Need or Offer (matching route, +/-12h window, and capacity).
    /// </summary>
    [HttpGet("suggestions")]
    [Produces("application/json")]
    [ProducesResponseType(typeof(PagedResult<TransportAdListModel>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<PagedResult<TransportAdListModel>>> GetSuggestions(
        [FromQuery][OpenApiStringEnum("Need", "Offer")] string? adType,
        [FromQuery] Guid adId,
        [FromQuery] int page = PaginationParams.DefaultPage,
        [FromQuery] int pageSize = PaginationParams.DefaultPageSize,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(adType)
            || (!string.Equals(adType.Trim(), "Need", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(adType.Trim(), "Offer", StringComparison.OrdinalIgnoreCase)))
        {
            return this.ValidationProblemResponse(
                "AdType must be 'Need' or 'Offer'.",
                field: "adType",
                errorCode: ApiErrorCodes.ValidationFailed);
        }

        if (adId == Guid.Empty)
        {
            return this.ValidationProblemResponse(
                "AdId is required.",
                field: "adId",
                errorCode: ApiErrorCodes.ValidationFailed);
        }

        var parsedAdType = string.Equals(adType.Trim(), "Need", StringComparison.OrdinalIgnoreCase)
            ? EAlertAdType.Need
            : EAlertAdType.Offer;

        var result = await _transportService.GetSuggestionsAsync(
            parsedAdType,
            adId,
            User.GetUserId()!.Value,
            page,
            pageSize,
            cancellationToken);
        return ToOkOrError(result);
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
        var result = await _transportService.OfferForNeedAsync(needId, request, User.GetUserId()!.Value, cancellationToken);
        return ToCreatedOrError(result);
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
        var result = await _transportService.RequestForOfferAsync(offerId, request, User.GetUserId()!.Value, cancellationToken);
        return ToCreatedOrError(result);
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
        var result = await _transportService.AcceptAsync(id, User.GetUserId()!.Value, cancellationToken);
        return ToOkOrError(result);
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
        var result = await _transportService.DeclineAsync(id, User.GetUserId()!.Value, cancellationToken);
        return ToOkOrError(result);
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
        var result = await _transportService.CancelAsync(id, request, User.GetUserId()!.Value, cancellationToken);
        return ToOkOrError(result);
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
        var result = await _transportService.CompleteAsync(id, User.GetUserId()!.Value, cancellationToken);
        return ToOkOrError(result);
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
        var result = await _transportService.ReportNoShowAsync(id, request, User.GetUserId()!.Value, cancellationToken);
        return ToOkOrError(result);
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
        var result = await _transportService.DisputeNoShowAsync(id, request, User.GetUserId()!.Value, cancellationToken);
        return ToOkOrError(result);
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
        var result = await _transportService.GetByIdAsync(id, User.GetUserId()!.Value, cancellationToken);
        return ToOkOrError(result);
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
        [FromQuery] int page = PaginationParams.DefaultPage,
        [FromQuery] int pageSize = PaginationParams.DefaultPageSize,
        [FromQuery][OpenApiStringEnum(typeof(ETransportStatus))] string? status = null,
        CancellationToken cancellationToken = default)
    {
        if (!TryParseOptionalStatus(status, out var parsedStatus))
        {
            return this.ValidationProblemResponse(
                "Status must be one of: Submitted, Accepted, Denied, Completed, Cancelled, NoShow, Expired.",
                field: "status",
                errorCode: ApiErrorCodes.ValidationFailed);
        }

        var result = await _transportService.GetForNeedAsync(
            needId,
            User.GetUserId()!.Value,
            page,
            pageSize,
            parsedStatus,
            cancellationToken);
        return ToOkOrError(result);
    }

    /// <summary>
    /// Gets a paginated view of the authenticated user's schedule (own open listings and matched rides; supports optional timeframe, role, status, needsReview, and needsAction filters).
    /// </summary>
    [HttpGet("schedule")]
    [Produces("application/json")]
    [ProducesResponseType(typeof(PagedResult<ScheduleItemModel>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<PagedResult<ScheduleItemModel>>> GetSchedule(
        [FromQuery] int page = PaginationParams.DefaultPage,
        [FromQuery] int pageSize = PaginationParams.DefaultPageSize,
        [FromQuery] bool includePast = false,
        [FromQuery][OpenApiStringEnum("upcoming", "past", "all")] string? timeframe = null,
        [FromQuery][OpenApiStringEnum("Passenger", "Driver")] string? role = null,
        [FromQuery][OpenApiStringEnum("Open", "Submitted", "Accepted", "Denied", "Completed", "Cancelled", "NoShow", "Expired", "CancelledOrDenied")] string? status = null,
        [FromQuery] bool needsReview = false,
        [FromQuery] bool needsAction = false,
        CancellationToken cancellationToken = default)
    {
        return await ExecuteScheduleQueryAsync(page, pageSize, includePast, timeframe, role, status, needsReview, needsAction, cancellationToken);
    }

    /// <summary>
    /// Gets a paginated view of the authenticated user's schedule (supports optional timeframe, role, status, needsReview, and needsAction filters).
    /// </summary>
    [HttpGet("schedule/paged")]
    [Produces("application/json")]
    [ProducesResponseType(typeof(PagedResult<ScheduleItemModel>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<PagedResult<ScheduleItemModel>>> GetSchedulePaged(
        [FromQuery] int page = PaginationParams.DefaultPage,
        [FromQuery] int pageSize = PaginationParams.DefaultPageSize,
        [FromQuery] bool includePast = false,
        [FromQuery][OpenApiStringEnum("upcoming", "past", "all")] string? timeframe = null,
        [FromQuery][OpenApiStringEnum("Passenger", "Driver")] string? role = null,
        [FromQuery][OpenApiStringEnum("Open", "Submitted", "Accepted", "Denied", "Completed", "Cancelled", "NoShow", "Expired", "CancelledOrDenied")] string? status = null,
        [FromQuery] bool needsReview = false,
        [FromQuery] bool needsAction = false,
        CancellationToken cancellationToken = default)
    {
        return await ExecuteScheduleQueryAsync(page, pageSize, includePast, timeframe, role, status, needsReview, needsAction, cancellationToken);
    }

    /// <summary>
    /// Gets the count of upcoming schedule requests awaiting the authenticated user's decision (optionally filtered by role).
    /// </summary>
    [HttpGet("schedule/needs-action-count")]
    [Produces("application/json")]
    [ProducesResponseType(typeof(ScheduleNeedsActionCountModel), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<ScheduleNeedsActionCountModel>> GetScheduleNeedsActionCount(
        [FromQuery][OpenApiStringEnum("Passenger", "Driver")] string? role = null,
        CancellationToken cancellationToken = default)
    {
        if (!TryParseOptionalNamed<ScheduleRoleFilter>(role, out var parsedRole))
        {
            return this.ValidationProblemResponse(
                "Role must be one of: Passenger, Driver.",
                field: "role",
                errorCode: ApiErrorCodes.ValidationFailed);
        }

        var result = await _transportService.GetScheduleNeedsActionCountAsync(
            User.GetUserId()!.Value,
            parsedRole,
            cancellationToken);
        return Ok(result);
    }

    private async Task<ActionResult<PagedResult<ScheduleItemModel>>> ExecuteScheduleQueryAsync(
        int page,
        int pageSize,
        bool includePast,
        string? timeframe,
        string? role,
        string? status,
        bool needsReview,
        bool needsAction,
        CancellationToken cancellationToken)
    {
        if (!TryParseOptionalNamed<ScheduleTimeframeFilter>(timeframe, out var parsedTimeframe))
        {
            return this.ValidationProblemResponse(
                "Timeframe must be one of: upcoming, past, all.",
                field: "timeframe",
                errorCode: ApiErrorCodes.ValidationFailed);
        }

        if (!TryParseOptionalNamed<ScheduleRoleFilter>(role, out var parsedRole))
        {
            return this.ValidationProblemResponse(
                "Role must be one of: Passenger, Driver.",
                field: "role",
                errorCode: ApiErrorCodes.ValidationFailed);
        }

        if (!TryParseOptionalNamed<ScheduleStatusFilter>(status, out var parsedStatus))
        {
            return this.ValidationProblemResponse(
                "Status must be one of: Open, Submitted, Accepted, Denied, Completed, Cancelled, NoShow, Expired, CancelledOrDenied.",
                field: "status",
                errorCode: ApiErrorCodes.ValidationFailed);
        }

        var items = await _transportService.GetSchedulePagedAsync(
            User.GetUserId()!.Value,
            page,
            pageSize,
            includePast,
            parsedTimeframe,
            parsedStatus,
            needsReview,
            parsedRole,
            needsAction,
            cancellationToken);
        return Ok(items);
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
        [FromQuery] int page = PaginationParams.DefaultPage,
        [FromQuery] int pageSize = PaginationParams.DefaultPageSize,
        [FromQuery][OpenApiStringEnum(typeof(ETransportStatus))] string? status = null,
        CancellationToken cancellationToken = default)
    {
        if (!TryParseOptionalStatus(status, out var parsedStatus))
        {
            return this.ValidationProblemResponse(
                "Status must be one of: Submitted, Accepted, Denied, Completed, Cancelled, NoShow, Expired.",
                field: "status",
                errorCode: ApiErrorCodes.ValidationFailed);
        }

        var result = await _transportService.GetForOfferAsync(
            offerId,
            User.GetUserId()!.Value,
            page,
            pageSize,
            parsedStatus,
            cancellationToken);
        return ToOkOrError(result);
    }

    /// <summary>
    /// Gets a paginated inbox of the authenticated user's ride conversations ordered by latest activity.
    /// </summary>
    [HttpGet("conversations")]
    [Produces("application/json")]
    [ProducesResponseType(typeof(ConversationsResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<ConversationsResponse>> GetConversations(
        [FromQuery] int page = PaginationParams.DefaultPage,
        [FromQuery] int pageSize = PaginationParams.DefaultPageSize,
        CancellationToken cancellationToken = default)
    {
        var conversations = await _chatService.GetConversationsAsync(
            User.GetUserId()!.Value,
            page,
            pageSize,
            cancellationToken);
        return Ok(conversations);
    }

    /// <summary>
    /// Gets cursor-paginated chat messages for a ride match (strictly scoped to the two participants).
    /// </summary>
    [HttpGet("{id:guid}/messages")]
    [Produces("application/json")]
    [ProducesResponseType(typeof(ChatMessagesResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ChatMessagesResponse>> GetMessages(
        Guid id,
        [FromQuery] int limit = 100,
        [FromQuery] Guid? before = null,
        [FromQuery] Guid? after = null,
        CancellationToken cancellationToken = default)
    {
        var result = await _chatService.GetMessagesAsync(id, User.GetUserId()!.Value, limit, before, after, cancellationToken);
        return ToOkOrError(result);
    }

    /// <summary>
    /// Marks all incoming unread chat messages on a ride match as read for the authenticated participant.
    /// </summary>
    [HttpPost("{id:guid}/messages/read")]
    [Produces("application/json")]
    [ProducesResponseType(typeof(MarkChatMessagesReadResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<MarkChatMessagesReadResponse>> MarkMessagesAsRead(
        Guid id,
        CancellationToken cancellationToken = default)
    {
        var result = await _chatService.MarkMessagesAsReadAsync(id, User.GetUserId()!.Value, cancellationToken);
        return ToOkOrError(result);
    }

    /// <summary>
    /// Sends a chat message on a ride match (strictly scoped to the two participants).
    /// </summary>
    [HttpPost("{id:guid}/messages")]
    [Idempotent]
    [EnableRateLimiting("chat")]
    [Consumes("application/json")]
    [Produces("application/json")]
    [ProducesResponseType(typeof(ChatMessageModel), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
    public async Task<ActionResult<ChatMessageModel>> SendMessage(
        Guid id,
        [FromBody] SendChatMessageRequest request,
        CancellationToken cancellationToken = default)
    {
        var result = await _chatService.SendMessageAsync(id, request, User.GetUserId()!.Value, cancellationToken);
        return ToCreatedOrError(result);
    }

    /// <summary>
    /// Exports an accepted ride match as an RFC 5545 iCalendar (.ics) file for the authenticated participant.
    /// </summary>
    [HttpGet("{id:guid}/calendar.ics")]
    [Produces("text/calendar")]
    [ProducesResponseType(typeof(string), StatusCodes.Status200OK, "text/calendar")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> ExportCalendar(
        Guid id,
        CancellationToken cancellationToken = default)
    {
        var result = await _tripShareService.GetCalendarExportAsync(
            id,
            User.GetUserId()!.Value,
            ResolveFrontendBaseUrl(),
            cancellationToken);
        if (result.Outcome != ServiceOutcome.Success)
        {
            return this.ToProblemActionResult(result);
        }

        return File(result.Data!.Content, "text/calendar; charset=utf-8", result.Data.FileName);
    }

    /// <summary>
    /// Creates or returns an active revocable trip safety share link for a participant of an accepted ride match.
    /// </summary>
    [HttpPost("{id:guid}/share-link")]
    [EnableRateLimiting("write")]
    [Produces("application/json")]
    [ProducesResponseType(typeof(TripShareLinkModel), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
    public async Task<ActionResult<TripShareLinkModel>> CreateShareLink(
        Guid id,
        CancellationToken cancellationToken = default)
    {
        var result = await _tripShareService.CreateOrGetShareLinkAsync(
            id,
            User.GetUserId()!.Value,
            ResolveFrontendBaseUrl(),
            cancellationToken);
        return ToOkOrError(result);
    }

    /// <summary>
    /// Immediately revokes the authenticated participant's active trip safety share link for a ride match.
    /// </summary>
    [HttpDelete("{id:guid}/share-link")]
    [Produces("application/json")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> RevokeShareLink(
        Guid id,
        CancellationToken cancellationToken = default)
    {
        var result = await _tripShareService.RevokeShareLinkAsync(
            id,
            User.GetUserId()!.Value,
            cancellationToken);
        return result.Outcome == ServiceOutcome.Success
            ? NoContent()
            : this.ToProblemActionResult(result);
    }

    private string ResolveFrontendBaseUrl()
    {
        var configuredBaseUrl = _configuration["Frontend:BaseUrl"];
        if (string.IsNullOrWhiteSpace(configuredBaseUrl))
        {
            configuredBaseUrl = _configuration.GetSection("Cors:AllowedOrigins").Get<string[]>()?.FirstOrDefault();
        }

        return Uri.TryCreate(configuredBaseUrl, UriKind.Absolute, out var parsedUri)
            && (parsedUri.Scheme == Uri.UriSchemeHttp || parsedUri.Scheme == Uri.UriSchemeHttps)
            ? configuredBaseUrl.TrimEnd('/')
            : "https://rideshare.ee";
    }

    private static bool TryParseOptionalStatus(string? status, out ETransportStatus? parsed) =>
        TryParseOptionalNamed(status, out parsed);

    private static bool TryParseOptionalNamed<TEnum>(string? value, out TEnum? parsed)
        where TEnum : struct, Enum
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            parsed = null;
            return true;
        }

        if (EnumParsingHelper.TryParseNamed<TEnum>(value, out var parsedValue))
        {
            parsed = parsedValue;
            return true;
        }

        parsed = null;
        return false;
    }

    private ActionResult<T> ToCreatedOrError<T>(ServiceResult<T> result) =>
        result.Outcome == ServiceOutcome.Success
            ? StatusCode(StatusCodes.Status201Created, result.Data)
            : this.ToProblemActionResult(result);

    private ActionResult<T> ToOkOrError<T>(ServiceResult<T> result) =>
        result.Outcome == ServiceOutcome.Success
            ? Ok(result.Data)
            : this.ToProblemActionResult(result);
}
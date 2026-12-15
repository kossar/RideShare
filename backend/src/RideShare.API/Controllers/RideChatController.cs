using Asp.Versioning;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using RideShare.API.Configuration;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Transport;
using RideShare.Application.Services;

namespace RideShare.API.Controllers;

/// <summary>
/// Controller for ride match conversations and real-time chat messages.
/// </summary>
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/Transports")]
[Tags("Transports")]
[ApiController]
[Authorize(AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme)]
public class RideChatController : ControllerBase
{
    private readonly IChatService _chatService;

    /// <summary>
    /// Initializes a new instance of <see cref="RideChatController"/>.
    /// </summary>
    public RideChatController(IChatService chatService)
    {
        _chatService = chatService;
    }

    /// <summary>
    /// Gets a paginated inbox of the authenticated user's ride conversations ordered by latest activity.
    /// </summary>
    [HttpGet("conversations")]
    [Produces("application/json")]
    [ProducesResponseType(typeof(ConversationsResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<ConversationsResponse>> GetConversations(
        [FromQuery] PagedQueryParams query,
        CancellationToken cancellationToken = default)
    {
        var conversations = await _chatService.GetConversationsAsync(
            User.GetUserId()!.Value,
            query.Page,
            query.PageSize,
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
        [FromQuery] ChatMessagesQueryParams query,
        CancellationToken cancellationToken = default)
    {
        var result = await _chatService.GetMessagesAsync(
            id,
            User.GetUserId()!.Value,
            query.Limit,
            query.Before,
            query.After,
            cancellationToken);
        return this.ToActionResult(result);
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
        return this.ToActionResult(result);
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
        return this.ToCreatedActionResult(result);
    }
}
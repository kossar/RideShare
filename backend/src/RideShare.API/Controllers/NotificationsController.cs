using Asp.Versioning;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RideShare.API.Configuration;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Notification;
using RideShare.Application.DTOs.Transport;
using RideShare.Application.Services;

namespace RideShare.API.Controllers;

/// <summary>
/// Controller for authenticated user in-app notifications.
/// </summary>
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/[controller]")]
[ApiController]
[Authorize(AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme)]
public class NotificationsController : ControllerBase
{
    private readonly INotificationService _notificationService;

    /// <summary>
    /// Initializes a new instance of <see cref="NotificationsController"/>.
    /// </summary>
    public NotificationsController(INotificationService notificationService)
    {
        _notificationService = notificationService;
    }

    /// <summary>
    /// Gets a paginated list of the authenticated user's notifications and total unread count (supports unreadOnly filter).
    /// </summary>
    [HttpGet]
    [Produces("application/json")]
    [ProducesResponseType(typeof(NotificationsResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<NotificationsResponse>> GetNotifications(
        [FromQuery] int page = PaginationParams.DefaultPage,
        [FromQuery] int pageSize = PaginationParams.DefaultPageSize,
        [FromQuery] bool unreadOnly = false,
        CancellationToken cancellationToken = default)
    {
        var response = await _notificationService.GetForUserAsync(
            User.GetUserId()!.Value,
            page,
            pageSize,
            unreadOnly,
            cancellationToken);
        return Ok(response);
    }

    /// <summary>
    /// Marks a single notification owned by the authenticated user as read.
    /// </summary>
    [HttpPost("{id:guid}/read")]
    [Produces("application/json")]
    [ProducesResponseType(typeof(NotificationModel), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<NotificationModel>> MarkAsRead(
        Guid id,
        CancellationToken cancellationToken = default)
    {
        var result = await _notificationService.MarkAsReadAsync(id, User.GetUserId()!.Value, cancellationToken);
        return result.Outcome == ServiceOutcome.Success
            ? Ok(result.Data)
            : this.ToProblemActionResult(result);
    }

    /// <summary>
    /// Marks all unread notifications for the authenticated user as read.
    /// </summary>
    [HttpPost("read-all")]
    [Produces("application/json")]
    [ProducesResponseType(typeof(MarkAllReadResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<MarkAllReadResponse>> MarkAllAsRead(
        CancellationToken cancellationToken = default)
    {
        var result = await _notificationService.MarkAllAsReadAsync(User.GetUserId()!.Value, cancellationToken);
        return Ok(result);
    }

    /// <summary>
    /// Gets the authenticated user's notification channel preferences.
    /// </summary>
    [HttpGet("preferences")]
    [Produces("application/json")]
    [ProducesResponseType(typeof(NotificationPreferencesResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<NotificationPreferencesResponse>> GetPreferences(
        CancellationToken cancellationToken = default)
    {
        var result = await _notificationService.GetPreferencesAsync(User.GetUserId()!.Value, cancellationToken);
        return Ok(result);
    }

    /// <summary>
    /// Updates the authenticated user's notification channel preferences.
    /// </summary>
    [HttpPut("preferences")]
    [Consumes("application/json")]
    [Produces("application/json")]
    [ProducesResponseType(typeof(NotificationPreferencesResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<NotificationPreferencesResponse>> UpdatePreferences(
        [FromBody] UpdateNotificationPreferencesRequest request,
        CancellationToken cancellationToken = default)
    {
        var result = await _notificationService.UpdatePreferencesAsync(
            User.GetUserId()!.Value,
            request,
            cancellationToken);
        return Ok(result);
    }
}
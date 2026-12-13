using Asp.Versioning;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RideShare.API.Configuration;
using RideShare.Application.Common;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Moderation;
using RideShare.Application.Services;

namespace RideShare.API.Controllers;

/// <summary>
/// Admin-only moderation endpoints for reports, listings, and user accounts.
/// </summary>
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/[controller]")]
[ApiController]
[Authorize(AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme, Roles = "Admin")]
public class AdminController : ControllerBase
{
    private readonly IModerationService _moderationService;

    /// <summary>
    /// Initializes a new instance of <see cref="AdminController"/>.
    /// </summary>
    public AdminController(IModerationService moderationService)
    {
        _moderationService = moderationService;
    }

    /// <summary>
    /// Lists paginated abuse reports, optionally filtered by status (Open, Resolved, Dismissed) and category.
    /// </summary>
    [HttpGet("reports")]
    [Produces("application/json")]
    [ProducesResponseType(typeof(PagedResult<ReportModel>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<PagedResult<ReportModel>>> GetReports(
        [FromQuery] GetReportsQuery query,
        CancellationToken cancellationToken = default)
    {
        var reports = await _moderationService.GetReportsAsync(
            query.Status,
            query.Page,
            query.PageSize,
            query.Category,
            cancellationToken);
        return Ok(reports);
    }

    /// <summary>
    /// Marks a report as Resolved or Dismissed with an optional note.
    /// </summary>
    [HttpPost("reports/{id:guid}/resolve")]
    [Consumes("application/json")]
    [Produces("application/json")]
    [ProducesResponseType(typeof(ReportModel), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ReportModel>> ResolveReport(
        Guid id,
        [FromBody] ResolveReportRequest request,
        CancellationToken cancellationToken = default)
    {
        var result = await _moderationService.ResolveReportAsync(id, request, User.GetUserId()!.Value, cancellationToken);
        return this.ToActionResult(result);
    }

    /// <summary>
    /// Soft-deletes (hides) a ride need or ride offer listing.
    /// </summary>
    [HttpDelete("ads/{adType}/{id:guid}")]
    [Produces("application/json")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> HideAd(
        [OpenApiStringEnum("Need", "Offer")] string adType,
        Guid id,
        CancellationToken cancellationToken = default)
    {
        var result = await _moderationService.HideAdAsync(adType, id, cancellationToken);
        return this.ToNoContentActionResult(result);
    }

    /// <summary>
    /// Soft-deletes an abusive or retaliatory review.
    /// </summary>
    [HttpDelete("reviews/{id:guid}")]
    [Produces("application/json")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> DeleteReview(Guid id, CancellationToken cancellationToken = default)
    {
        var result = await _moderationService.DeleteReviewAsync(id, User.GetUserId()!.Value, cancellationToken);
        return this.ToNoContentActionResult(result);
    }

    /// <summary>
    /// Lists paginated non-deleted user accounts for moderation.
    /// </summary>
    [HttpGet("users")]
    [Produces("application/json")]
    [ProducesResponseType(typeof(PagedResult<AdminUserModel>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<PagedResult<AdminUserModel>>> GetUsers(
        [FromQuery] GetAdminUsersQuery query,
        CancellationToken cancellationToken = default)
    {
        var results = await _moderationService.GetUsersAsync(
            query.Search,
            query.Page,
            query.PageSize,
            cancellationToken);
        return Ok(results);
    }

    /// <summary>
    /// Locks/suspends a user account so they cannot log in or use existing tokens.
    /// </summary>
    [HttpPost("users/{id:guid}/lock")]
    [Produces("application/json")]
    [ProducesResponseType(typeof(AdminUserModel), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<AdminUserModel>> LockUser(Guid id, CancellationToken cancellationToken = default)
    {
        var result = await _moderationService.LockUserAsync(id, User.GetUserId()!.Value, cancellationToken);
        return this.ToActionResult(result);
    }

    /// <summary>
    /// Unlocks a previously suspended user account.
    /// </summary>
    [HttpPost("users/{id:guid}/unlock")]
    [Produces("application/json")]
    [ProducesResponseType(typeof(AdminUserModel), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<AdminUserModel>> UnlockUser(Guid id, CancellationToken cancellationToken = default)
    {
        var result = await _moderationService.UnlockUserAsync(id, User.GetUserId()!.Value, cancellationToken);
        return this.ToActionResult(result);
    }

    /// <summary>
    /// Clears an active repeat-offender no-show cooldown for a user account.
    /// </summary>
    [HttpPost("users/{id:guid}/clear-cooldown")]
    [Produces("application/json")]
    [ProducesResponseType(typeof(AdminUserModel), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<AdminUserModel>> ClearNoShowCooldown(Guid id, CancellationToken cancellationToken = default)
    {
        var result = await _moderationService.ClearNoShowCooldownAsync(id, User.GetUserId()!.Value, cancellationToken);
        return this.ToActionResult(result);
    }
}
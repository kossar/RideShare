using Asp.Versioning;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using RideShare.API.Configuration;
using RideShare.Application.Common;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Moderation;
using RideShare.Application.Helpers;
using RideShare.Application.Services;
using RideShare.Domain.Enums;
using RideShare.Domain.Identity;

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
    private readonly UserManager<User> _userManager;
    private readonly ILogger<AdminController> _logger;

    /// <summary>
    /// Initializes a new instance of <see cref="AdminController"/>.
    /// </summary>
    public AdminController(
        IModerationService moderationService,
        UserManager<User> userManager,
        ILogger<AdminController> logger)
    {
        _moderationService = moderationService;
        _userManager = userManager;
        _logger = logger;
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
        [FromQuery][OpenApiStringEnum(typeof(EReportStatus))] string? status = null,
        [FromQuery][OpenApiStringEnum(typeof(EReportCategory))] string? category = null,
        [FromQuery] int page = PaginationParams.DefaultPage,
        [FromQuery] int pageSize = PaginationParams.DefaultPageSize,
        CancellationToken cancellationToken = default)
    {
        if (!string.IsNullOrWhiteSpace(status) && !EnumParsingHelper.TryParseNamed<EReportStatus>(status, out _))
        {
            return this.ValidationProblemResponse(
                "Status must be one of: Open, Resolved, Dismissed.",
                field: "status",
                errorCode: ApiErrorCodes.ValidationFailed);
        }

        if (!string.IsNullOrWhiteSpace(category) && !EnumParsingHelper.TryParseNamed<EReportCategory>(category, out _))
        {
            return this.ValidationProblemResponse(
                "Category must be one of: Harassment, UnsafeBehavior, SpamScam, NoShow, Other.",
                field: "category",
                errorCode: ApiErrorCodes.ValidationFailed);
        }

        var reports = await _moderationService.GetReportsAsync(status, page, pageSize, category, cancellationToken);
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
        var result = await _moderationService.DeleteReviewAsync(id, cancellationToken);
        return result.Match<IActionResult>(
            () =>
            {
                _logger.LogInformation("Admin {AdminId} soft-deleted review {ReviewId}", User.GetUserId()!.Value, id);
                return NoContent();
            },
            failure => this.ToProblemActionResult(failure));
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
        [FromQuery] string? search = null,
        [FromQuery] int page = PaginationParams.DefaultPage,
        [FromQuery] int pageSize = PaginationParams.DefaultPageSize,
        CancellationToken cancellationToken = default)
    {
        var results = await _moderationService.GetUsersAsync(search, page, pageSize, cancellationToken);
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
        var adminUserId = User.GetUserId()!.Value;
        if (id == adminUserId)
        {
            return this.ValidationProblemResponse(
                "You cannot lock your own account.",
                errorCode: ApiErrorCodes.BadRequest);
        }

        var result = await _moderationService.ExecuteLockUserAsync(
            id,
            async ct =>
            {
                ct.ThrowIfCancellationRequested();
                var user = await _userManager.FindByIdAsync(id.ToString());
                if (user == null || user.IsDeleted)
                {
                    return ServiceResult.NotFound<AdminUserModel>("User not found.");
                }

                ct.ThrowIfCancellationRequested();
                if (await _userManager.IsInRoleAsync(user, "Admin"))
                {
                    return ServiceResult.BadRequest<AdminUserModel>("Cannot lock an Admin account.");
                }

                ct.ThrowIfCancellationRequested();
                user.LockoutEnabled = true;
                user.LockoutEnd = DateTimeOffset.MaxValue;
                user.ModifiedAt = DateTime.UtcNow;

                var updateResult = await _userManager.UpdateAsync(user);
                if (!updateResult.Succeeded)
                {
                    var errors = updateResult.Errors.Select(e => e.Description).Where(d => !string.IsNullOrWhiteSpace(d)).ToArray();
                    return ServiceResult.BadRequest<AdminUserModel>(errors.Length > 0 ? errors : ["Failed to update user."]);
                }

                ct.ThrowIfCancellationRequested();
                var stampResult = await _userManager.UpdateSecurityStampAsync(user);
                if (!stampResult.Succeeded)
                {
                    var errors = stampResult.Errors.Select(e => e.Description).Where(d => !string.IsNullOrWhiteSpace(d)).ToArray();
                    return ServiceResult.BadRequest<AdminUserModel>(errors.Length > 0 ? errors : ["Failed to update security stamp."]);
                }

                return ServiceResult.Ok(new AdminUserModel
                {
                    Id = user.Id,
                    FirstName = user.FirstName,
                    LastName = user.LastName,
                    Email = user.Email ?? string.Empty,
                    PhoneNumber = user.PhoneNumber,
                    IsLockedOut = true,
                    IsAdmin = false,
                    CreatedAt = user.CreatedAt
                });
            },
            cancellationToken);

        if (!result.IsSuccess)
        {
            return this.ToProblemActionResult(result);
        }

        _logger.LogInformation("Admin {AdminId} locked user {TargetUserId}", adminUserId, id);
        return Ok(result.Data);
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
        cancellationToken.ThrowIfCancellationRequested();
        var user = await _userManager.FindByIdAsync(id.ToString());
        if (user == null || user.IsDeleted)
        {
            return this.ProblemResponse(StatusCodes.Status404NotFound, "User not found.");
        }

        cancellationToken.ThrowIfCancellationRequested();
        user.LockoutEnd = null;
        user.AccessFailedCount = 0;
        user.ModifiedAt = DateTime.UtcNow;

        var updateResult = await _userManager.UpdateAsync(user);
        if (!updateResult.Succeeded)
        {
            return this.ValidationProblemResponse(
                updateResult.Errors.Select(e => e.Description).ToArray(),
                fallbackTitle: "Failed to unlock user.",
                errorCode: ApiErrorCodes.BadRequest);
        }

        cancellationToken.ThrowIfCancellationRequested();
        var isAdmin = await _userManager.IsInRoleAsync(user, "Admin");
        _logger.LogInformation("Admin {AdminId} unlocked user {TargetUserId}", User.GetUserId()!.Value, user.Id);

        return Ok(new AdminUserModel
        {
            Id = user.Id,
            FirstName = user.FirstName,
            LastName = user.LastName,
            Email = user.Email ?? string.Empty,
            PhoneNumber = user.PhoneNumber,
            IsLockedOut = false,
            IsAdmin = isAdmin,
            NoShowCooldownUntilUtc = user.NoShowCooldownUntilUtc,
            CreatedAt = user.CreatedAt
        });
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
        var user = await _userManager.FindByIdAsync(id.ToString());
        if (user == null || user.IsDeleted)
        {
            return this.ProblemResponse(StatusCodes.Status404NotFound, "User not found.");
        }

        var result = await _moderationService.ClearNoShowCooldownAsync(id, cancellationToken);
        if (!result.IsSuccess)
        {
            return this.ToProblemActionResult(result);
        }

        var isAdmin = await _userManager.IsInRoleAsync(user, "Admin");
        var isLockedOut = user.LockoutEnabled && user.LockoutEnd.HasValue && user.LockoutEnd.Value > DateTimeOffset.UtcNow;
        _logger.LogInformation("Admin {AdminId} cleared no-show cooldown for user {TargetUserId}", User.GetUserId()!.Value, user.Id);

        return Ok(new AdminUserModel
        {
            Id = user.Id,
            FirstName = user.FirstName,
            LastName = user.LastName,
            Email = user.Email ?? string.Empty,
            PhoneNumber = user.PhoneNumber,
            IsLockedOut = isLockedOut,
            IsAdmin = isAdmin,
            NoShowCooldownUntilUtc = null,
            CreatedAt = user.CreatedAt
        });
    }
}
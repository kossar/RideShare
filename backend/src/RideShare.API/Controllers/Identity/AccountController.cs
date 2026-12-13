using Asp.Versioning;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Localization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.RateLimiting;
using RideShare.API.Configuration;
using RideShare.Application.Common;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Identity;
using RideShare.Application.DTOs.Transport;
using RideShare.Application.Services;

namespace RideShare.API.Controllers.Identity;

/// <summary>
/// Controller for account authentication, profile management, and password changes.
/// </summary>
[ApiController]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/[controller]/[action]")]
public class AccountController : ControllerBase
{
    private readonly IAccountService _accountService;
    private readonly IUserBlockService _userBlockService;

    /// <summary>
    /// Initializes a new instance of <see cref="AccountController"/>.
    /// </summary>
    public AccountController(IAccountService accountService, IUserBlockService userBlockService)
    {
        _accountService = accountService;
        _userBlockService = userBlockService;
    }

    /// <summary>
    /// Logging in endpoint.
    /// </summary>
    [HttpPost]
    [EnableRateLimiting("auth")]
    [Produces("application/json")]
    [Consumes("application/json")]
    [ProducesResponseType(typeof(JwtResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status423Locked)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
    public async Task<ActionResult<JwtResponse>> Login([FromBody] Login dto, CancellationToken cancellationToken)
    {
        var userAgent = Request.Headers.UserAgent.ToString();
        var result = await _accountService.LoginAsync(dto, userAgent, cancellationToken);
        return ToActionResult(result);
    }

    /// <summary>
    /// User registration endpoint.
    /// </summary>
    [HttpPost]
    [EnableRateLimiting("auth")]
    [Produces("application/json")]
    [Consumes("application/json")]
    [ProducesResponseType(typeof(JwtResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
    public async Task<ActionResult<JwtResponse>> Register([FromBody] Register dto, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(dto.PreferredLocale))
        {
            var cultureFeature = HttpContext.Features.Get<IRequestCultureFeature>();
            if (cultureFeature?.Provider != null)
            {
                dto.PreferredLocale = SupportedLocales.NormalizeOrNull(cultureFeature.RequestCulture.UICulture.Name);
            }
        }

        var userAgent = Request.Headers.UserAgent.ToString();
        var result = await _accountService.RegisterAsync(dto, userAgent, cancellationToken);
        return ToActionResult(result);
    }

    /// <summary>
    /// Rotates a refresh token and issues a new short-lived JWT access token and refresh token.
    /// </summary>
    [HttpPost]
    [AllowAnonymous]
    [EnableRateLimiting("auth")]
    [Produces("application/json")]
    [Consumes("application/json")]
    [ProducesResponseType(typeof(JwtResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
    public async Task<ActionResult<JwtResponse>> Refresh([FromBody] RefreshTokenRequest dto, CancellationToken cancellationToken)
    {
        string? idempotencyKey = null;
        if (Request.Headers.TryGetValue(IdempotencyHeaders.Key, out var rawKeys))
        {
            if (rawKeys.Count > 1)
            {
                return this.ValidationProblemResponse(
                    "Multiple Idempotency-Key headers are not supported.",
                    field: IdempotencyHeaders.Key,
                    errorCode: ApiErrorCodes.InvalidIdempotencyKey);
            }

            var trimmed = rawKeys[0]?.Trim() ?? string.Empty;
            if (trimmed.Length == 0)
            {
                return this.ValidationProblemResponse(
                    "Idempotency-Key header cannot be empty.",
                    field: IdempotencyHeaders.Key,
                    errorCode: ApiErrorCodes.InvalidIdempotencyKey);
            }

            if (trimmed.Length > IdempotencyHeaders.MaxKeyLength)
            {
                return this.ValidationProblemResponse(
                    $"Idempotency-Key header cannot exceed {IdempotencyHeaders.MaxKeyLength} characters.",
                    field: IdempotencyHeaders.Key,
                    errorCode: ApiErrorCodes.InvalidIdempotencyKey);
            }

            idempotencyKey = trimmed;
        }

        var userAgent = Request.Headers.UserAgent.ToString();
        var result = await _accountService.RefreshAsync(dto, userAgent, idempotencyKey, cancellationToken);
        return ToActionResult(result);
    }

    /// <summary>
    /// Revokes the provided refresh token family (or the current authenticated session).
    /// </summary>
    [HttpPost]
    [AllowAnonymous]
    [Produces("application/json")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> Logout(
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] LogoutRequest? dto = null,
        CancellationToken cancellationToken = default)
    {
        var result = await _accountService.LogoutAsync(dto, User.GetUserId(), User.GetSessionId(), cancellationToken);
        return result.Outcome switch
        {
            AccountOutcome.Success => NoContent(),
            AccountOutcome.Unauthorized => this.ProblemResponse(
                StatusCodes.Status401Unauthorized,
                CombineErrors(result.Errors, "Unauthorized."),
                errorCode: result.ErrorCode ?? ApiErrorCodes.Unauthorized),
            _ => this.ValidationProblemResponse(
                result.Errors,
                "Bad request.",
                errorCode: result.ErrorCode ?? ApiErrorCodes.BadRequest)
        };
    }

    /// <summary>
    /// Gets a paginated list of active login sessions for the authenticated user.
    /// </summary>
    [HttpGet]
    [ActionName("Sessions")]
    [Authorize(AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme)]
    [Produces("application/json")]
    [ProducesResponseType(typeof(PagedResult<SessionModel>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<PagedResult<SessionModel>>> GetSessions(
        [FromQuery] int page = PaginationParams.DefaultPage,
        [FromQuery] int pageSize = PaginationParams.DefaultPageSize,
        CancellationToken cancellationToken = default)
    {
        var userId = User.GetUserId();
        if (userId == null)
        {
            return UnauthorizedProblem();
        }

        var result = await _accountService.GetSessionsAsync(userId.Value, User.GetSessionId(), page, pageSize, cancellationToken);
        return ToActionResult(result);
    }

    /// <summary>
    /// Revokes a specific active session belonging to the authenticated user.
    /// </summary>
    [HttpDelete("{id:guid}")]
    [ActionName("Sessions")]
    [Authorize(AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme)]
    [Produces("application/json")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> RevokeSession(Guid id, CancellationToken cancellationToken)
    {
        var userId = User.GetUserId();
        if (userId == null)
        {
            return UnauthorizedProblem();
        }

        var result = await _accountService.RevokeSessionAsync(userId.Value, id, cancellationToken);
        return result.Outcome switch
        {
            AccountOutcome.Success => NoContent(),
            AccountOutcome.NotFound => this.ProblemResponse(
                StatusCodes.Status404NotFound,
                CombineErrors(result.Errors, "Session not found."),
                errorCode: result.ErrorCode ?? ApiErrorCodes.NotFound),
            _ => this.ValidationProblemResponse(
                result.Errors,
                "Bad request.",
                errorCode: result.ErrorCode ?? ApiErrorCodes.BadRequest)
        };
    }

    /// <summary>
    /// Revokes all active sessions for the authenticated user except the current session.
    /// </summary>
    [HttpDelete]
    [ActionName("Sessions")]
    [Authorize(AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme)]
    [Produces("application/json")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> RevokeOtherSessions(CancellationToken cancellationToken)
    {
        var userId = User.GetUserId();
        if (userId == null)
        {
            return UnauthorizedProblem();
        }

        await _accountService.RevokeOtherSessionsAsync(userId.Value, User.GetSessionId(), cancellationToken);
        return NoContent();
    }

    /// <summary>
    /// Gets the authenticated user's profile.
    /// </summary>
    [HttpGet]
    [ActionName("Profile")]
    [Authorize(AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme)]
    [Produces("application/json")]
    [ProducesResponseType(typeof(UserProfile), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<UserProfile>> GetProfile(CancellationToken cancellationToken)
    {
        var userId = User.GetUserId();
        if (userId == null)
        {
            return UnauthorizedProblem();
        }

        var result = await _accountService.GetProfileAsync(userId.Value, cancellationToken);
        return ToActionResult(result);
    }

    /// <summary>
    /// Updates the authenticated user's profile and returns a refreshed JWT when the email changes.
    /// </summary>
    [HttpPut]
    [ActionName("Profile")]
    [Authorize(AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme)]
    [Produces("application/json")]
    [Consumes("application/json")]
    [ProducesResponseType(typeof(UserProfile), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<UserProfile>> UpdateProfile([FromBody] UpdateProfileRequest dto, CancellationToken cancellationToken)
    {
        var userId = User.GetUserId();
        if (userId == null)
        {
            return UnauthorizedProblem();
        }

        var userAgent = Request.Headers.UserAgent.ToString();
        var result = await _accountService.UpdateProfileAsync(
            userId.Value,
            dto,
            userAgent,
            User.GetSessionId(),
            cancellationToken);
        return ToActionResult(result);
    }

    /// <summary>
    /// Changes the authenticated user's password and returns a refreshed JWT token.
    /// </summary>
    [HttpPost]
    [ActionName("ChangePassword")]
    [Authorize(AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme)]
    [EnableRateLimiting("auth")]
    [Produces("application/json")]
    [Consumes("application/json")]
    [ProducesResponseType(typeof(JwtResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
    public async Task<ActionResult<JwtResponse>> ChangePassword([FromBody] ChangePasswordRequest dto, CancellationToken cancellationToken)
    {
        var userId = User.GetUserId();
        if (userId == null)
        {
            return UnauthorizedProblem();
        }

        var userAgent = Request.Headers.UserAgent.ToString();
        var result = await _accountService.ChangePasswordAsync(
            userId.Value,
            dto,
            userAgent,
            User.GetSessionId(),
            cancellationToken);
        return ToActionResult(result);
    }

    /// <summary>
    /// Initiates a password reset flow by emailing a reset link if the account exists.
    /// Always returns 200 OK to prevent account enumeration.
    /// </summary>
    [HttpPost]
    [AllowAnonymous]
    [EnableRateLimiting("auth")]
    [Produces("application/json")]
    [Consumes("application/json")]
    [ProducesResponseType(typeof(Message), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
    public async Task<ActionResult<Message>> ForgotPassword([FromBody] ForgotPasswordRequest dto, CancellationToken cancellationToken)
    {
        var result = await _accountService.ForgotPasswordAsync(dto, cancellationToken);
        return ToActionResult(result);
    }

    /// <summary>
    /// Resets a user's password using a valid password reset token and invalidates existing sessions.
    /// </summary>
    [HttpPost]
    [AllowAnonymous]
    [EnableRateLimiting("auth")]
    [Produces("application/json")]
    [Consumes("application/json")]
    [ProducesResponseType(typeof(Message), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
    public async Task<ActionResult<Message>> ResetPassword([FromBody] ResetPasswordRequest dto, CancellationToken cancellationToken)
    {
        var result = await _accountService.ResetPasswordAsync(dto, cancellationToken);
        return ToActionResult(result);
    }

    /// <summary>
    /// Confirms a user's email address using a valid confirmation token.
    /// </summary>
    [HttpPost]
    [AllowAnonymous]
    [EnableRateLimiting("auth")]
    [Produces("application/json")]
    [Consumes("application/json")]
    [ProducesResponseType(typeof(Message), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
    public async Task<ActionResult<Message>> ConfirmEmail([FromBody] ConfirmEmailRequest dto, CancellationToken cancellationToken)
    {
        var result = await _accountService.ConfirmEmailAsync(dto, cancellationToken);
        return ToActionResult(result);
    }

    /// <summary>
    /// Re-sends an email verification link to the authenticated user's email address.
    /// </summary>
    [HttpPost]
    [Authorize(AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme)]
    [EnableRateLimiting("auth")]
    [Produces("application/json")]
    [ProducesResponseType(typeof(Message), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
    public async Task<ActionResult<Message>> ResendConfirmationEmail(CancellationToken cancellationToken)
    {
        var userId = User.GetUserId();
        if (userId == null)
        {
            return UnauthorizedProblem();
        }

        var result = await _accountService.ResendConfirmationEmailAsync(userId.Value, cancellationToken);
        return ToActionResult(result);
    }

    /// <summary>
    /// Exports the authenticated user's personal data (profile, vehicles, locations, ads, bookings, reviews, notifications).
    /// </summary>
    [HttpGet]
    [ActionName("ExportData")]
    [Authorize(AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme)]
    [EnableRateLimiting("auth")]
    [Produces("application/json")]
    [ProducesResponseType(typeof(AccountDataExportModel), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
    public async Task<ActionResult<AccountDataExportModel>> ExportData(CancellationToken cancellationToken)
    {
        var userId = User.GetUserId();
        if (userId == null)
        {
            return UnauthorizedProblem();
        }

        var result = await _accountService.ExportDataAsync(userId.Value, cancellationToken);
        return ToActionResult(result);
    }

    /// <summary>
    /// Soft-deletes and anonymizes the authenticated user's account.
    /// </summary>
    [HttpDelete]
    [ActionName("Profile")]
    [Authorize(AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme)]
    [Produces("application/json")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> DeleteProfile(CancellationToken cancellationToken)
    {
        var userId = User.GetUserId();
        if (userId == null)
        {
            return UnauthorizedProblem();
        }

        var result = await _accountService.DeleteProfileAsync(userId.Value, cancellationToken);
        return result.Outcome switch
        {
            AccountOutcome.Success => NoContent(),
            AccountOutcome.NotFound => this.ProblemResponse(
                StatusCodes.Status404NotFound,
                CombineErrors(result.Errors, "User not found."),
                errorCode: result.ErrorCode ?? ApiErrorCodes.NotFound),
            AccountOutcome.BadRequest => this.ValidationProblemResponse(
                result.Errors,
                "Bad request.",
                errorCode: result.ErrorCode ?? ApiErrorCodes.BadRequest),
            _ => this.ProblemResponse(
                StatusCodes.Status401Unauthorized,
                CombineErrors(result.Errors, "Unauthorized."),
                errorCode: result.ErrorCode ?? ApiErrorCodes.Unauthorized)
        };
    }

    /// <summary>
    /// Gets a paginated list of users blocked by the authenticated user.
    /// </summary>
    [HttpGet]
    [ActionName("Blocks")]
    [Authorize(AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme)]
    [Produces("application/json")]
    [ProducesResponseType(typeof(PagedResult<BlockedUserModel>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<PagedResult<BlockedUserModel>>> GetBlocks(
        [FromQuery] int page = PaginationParams.DefaultPage,
        [FromQuery] int pageSize = PaginationParams.DefaultPageSize,
        CancellationToken cancellationToken = default)
    {
        var userId = User.GetUserId();
        if (userId == null)
        {
            return UnauthorizedProblem();
        }

        var blocks = await _userBlockService.GetBlocksAsync(userId.Value, page, pageSize, cancellationToken);
        return Ok(blocks);
    }

    /// <summary>
    /// Blocks another user so they cannot send ride offers, seat requests, or chat messages to the caller.
    /// </summary>
    [HttpPost]
    [ActionName("Blocks")]
    [Idempotent]
    [Authorize(AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme)]
    [Consumes("application/json")]
    [Produces("application/json")]
    [ProducesResponseType(typeof(BlockedUserModel), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<BlockedUserModel>> BlockUser(
        [FromBody] CreateUserBlockRequest dto,
        CancellationToken cancellationToken = default)
    {
        var userId = User.GetUserId();
        if (userId == null)
        {
            return UnauthorizedProblem();
        }

        var result = await _userBlockService.BlockUserAsync(userId.Value, dto, cancellationToken);
        return result.Outcome == ServiceOutcome.Success
            ? StatusCode(StatusCodes.Status201Created, result.Data)
            : this.ToProblemActionResult(result);
    }

    /// <summary>
    /// Unblocks a previously blocked user.
    /// </summary>
    [HttpDelete("{blockedUserId:guid}")]
    [ActionName("Blocks")]
    [Authorize(AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme)]
    [Produces("application/json")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> UnblockUser(
        Guid blockedUserId,
        CancellationToken cancellationToken = default)
    {
        var userId = User.GetUserId();
        if (userId == null)
        {
            return UnauthorizedProblem();
        }

        var result = await _userBlockService.UnblockUserAsync(userId.Value, blockedUserId, cancellationToken);
        return result.Outcome == ServiceOutcome.Success
            ? NoContent()
            : this.ToProblemActionResult(result);
    }

    private ActionResult UnauthorizedProblem() =>
        this.ProblemResponse(
            StatusCodes.Status401Unauthorized,
            "Authentication is required to access this resource.",
            errorCode: ApiErrorCodes.Unauthorized);

    private ActionResult<T> ToActionResult<T>(AccountResult<T> result) => result.Outcome switch
    {
        AccountOutcome.Success => Ok(result.Data),
        AccountOutcome.Unauthorized => this.ProblemResponse(
            StatusCodes.Status401Unauthorized,
            CombineErrors(result.Errors, "Unauthorized."),
            errorCode: result.ErrorCode ?? ApiErrorCodes.Unauthorized),
        AccountOutcome.LockedOut => this.ProblemResponse(
            StatusCodes.Status423Locked,
            CombineErrors(result.Errors, "Account is locked."),
            errorCode: result.ErrorCode ?? ApiErrorCodes.AccountLocked),
        AccountOutcome.NotFound => this.ProblemResponse(
            StatusCodes.Status404NotFound,
            CombineErrors(result.Errors, "Not found."),
            errorCode: result.ErrorCode ?? ApiErrorCodes.NotFound),
        _ => this.ValidationProblemResponse(
            result.Errors,
            "Bad request.",
            errorCode: result.ErrorCode ?? ApiErrorCodes.BadRequest)
    };

    private static string CombineErrors(List<string> errors, string fallback) =>
        errors.Count > 0 ? string.Join(" ", errors) : fallback;
}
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

    /// <summary>
    /// Initializes a new instance of <see cref="AccountController"/>.
    /// </summary>
    public AccountController(IAccountService accountService)
    {
        _accountService = accountService;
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
        return this.ToActionResult(result);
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
        var cultureFeature = HttpContext.Features.Get<IRequestCultureFeature>();
        var fallbackLocale = cultureFeature?.Provider != null
            ? SupportedLocales.NormalizeOrNull(cultureFeature.RequestCulture.UICulture.Name)
            : null;

        var userAgent = Request.Headers.UserAgent.ToString();
        var result = await _accountService.RegisterAsync(dto, userAgent, fallbackLocale, cancellationToken);
        return this.ToActionResult(result);
    }

    /// <summary>
    /// Rotates a refresh token and issues a new short-lived JWT access token and refresh token.
    /// </summary>
    [HttpPost]
    [AllowAnonymous]
    [ValidateIdempotencyKey]
    [EnableRateLimiting("auth")]
    [Produces("application/json")]
    [Consumes("application/json")]
    [ProducesResponseType(typeof(JwtResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
    public async Task<ActionResult<JwtResponse>> Refresh([FromBody] RefreshTokenRequest dto, CancellationToken cancellationToken)
    {
        var idempotencyKey = IdempotencyHeaders.GetValidatedKey(HttpContext);
        var userAgent = Request.Headers.UserAgent.ToString();
        var result = await _accountService.RefreshAsync(dto, userAgent, idempotencyKey, cancellationToken);
        return this.ToActionResult(result);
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
        return this.ToNoContentActionResult(result);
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
        [FromQuery] PagedQueryParams query,
        CancellationToken cancellationToken = default)
    {
        var result = await _accountService.GetSessionsAsync(
            User.GetUserId()!.Value,
            User.GetSessionId(),
            query.Page,
            query.PageSize,
            cancellationToken);
        return this.ToActionResult(result);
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
        var result = await _accountService.RevokeSessionAsync(User.GetUserId()!.Value, id, cancellationToken);
        return this.ToNoContentActionResult(result);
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
        var result = await _accountService.RevokeOtherSessionsAsync(User.GetUserId()!.Value, User.GetSessionId(), cancellationToken);
        return this.ToNoContentActionResult(result);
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
        var result = await _accountService.GetProfileAsync(User.GetUserId()!.Value, cancellationToken);
        return this.ToActionResult(result);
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
        var userAgent = Request.Headers.UserAgent.ToString();
        var result = await _accountService.UpdateProfileAsync(
            User.GetUserId()!.Value,
            dto,
            userAgent,
            User.GetSessionId(),
            cancellationToken);
        return this.ToActionResult(result);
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
        var userAgent = Request.Headers.UserAgent.ToString();
        var result = await _accountService.ChangePasswordAsync(
            User.GetUserId()!.Value,
            dto,
            userAgent,
            User.GetSessionId(),
            cancellationToken);
        return this.ToActionResult(result);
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
        return this.ToActionResult(result);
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
        return this.ToActionResult(result);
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
        return this.ToActionResult(result);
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
        var result = await _accountService.ResendConfirmationEmailAsync(User.GetUserId()!.Value, cancellationToken);
        return this.ToActionResult(result);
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
        var result = await _accountService.ExportDataAsync(User.GetUserId()!.Value, cancellationToken);
        return this.ToActionResult(result);
    }

    /// <summary>
    /// Soft-deletes and anonymizes the authenticated user's account.
    /// </summary>
    [HttpDelete]
    [ActionName("Profile")]
    [Authorize(AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme)]
    [Produces("application/json")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> DeleteProfile(CancellationToken cancellationToken)
    {
        var result = await _accountService.DeleteProfileAsync(User.GetUserId()!.Value, cancellationToken);
        return this.ToNoContentActionResult(result);
    }
}
using System.Net.Mail;
using Asp.Versioning;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using RideShare.API.Configuration;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Identity;
using RideShare.Application.Services;
using RideShare.Domain.Identity;

namespace RideShare.API.Controllers.Identity;

/// <summary>
/// Controller for Login and Register.
/// </summary>
[ApiController]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/[controller]/[action]")]
public class AccountController : ControllerBase
{
    private readonly SignInManager<User> _signInManager;
    private readonly UserManager<User> _userManager;
    private readonly ILogger<AccountController> _logger;
    private readonly IConfiguration _configuration;
    private readonly IReviewService _reviewService;

    /// <summary>
    /// Constructor of account controller.
    /// </summary>
    public AccountController(
        SignInManager<User> signInManager,
        UserManager<User> userManager,
        ILogger<AccountController> logger,
        IConfiguration configuration,
        IReviewService reviewService)
    {
        _signInManager = signInManager;
        _userManager = userManager;
        _logger = logger;
        _configuration = configuration;
        _reviewService = reviewService;
    }

    /// <summary>
    /// Logging in endpoint.
    /// </summary>
    /// <param name="dto">Login credentials.</param>
    /// <returns>JWT token response or error.</returns>
    [HttpPost]
    [EnableRateLimiting("auth")]
    [Produces("application/json")]
    [Consumes("application/json")]
    [ProducesResponseType(typeof(JwtResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(Message), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(Message), StatusCodes.Status423Locked)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
    public async Task<ActionResult<JwtResponse>> Login([FromBody] Login dto)
    {
        var appUser = await _userManager.FindByEmailAsync(dto.Email);
        if (appUser == null || appUser.IsDeleted)
        {
            _logger.LogWarning("WebApi login failed: user not found or deleted");
            return Unauthorized(new Message("Invalid email or password."));
        }

        var result = await _signInManager.CheckPasswordSignInAsync(appUser, dto.Password, lockoutOnFailure: true);
        if (result.IsLockedOut)
        {
            _logger.LogWarning("WebApi login blocked: user {UserId} is locked out", appUser.Id);
            return StatusCode(StatusCodes.Status423Locked,
                new Message("Account is temporarily locked due to multiple failed login attempts."));
        }

        if (result.Succeeded)
        {
            var claimsPrincipal = await _signInManager.CreateUserPrincipalAsync(appUser);
            var jwt = IdentityExtensions.GenerateJwt(
                claimsPrincipal.Claims,
                _configuration["JWT:Key"]!,
                _configuration["JWT:Issuer"]!,
                _configuration["JWT:Issuer"]!,
                DateTime.UtcNow.AddDays(_configuration.GetValue("JWT:ExpireDays", 7))
            );
            _logger.LogInformation("WebApi login succeeded for user {UserId}", appUser.Id);
            return Ok(new JwtResponse
            {
                Token = jwt,
                Firstname = appUser.FirstName,
                Lastname = appUser.LastName
            });
        }

        _logger.LogWarning("WebApi login failed: bad password for user {UserId}", appUser.Id);
        return Unauthorized(new Message("Invalid email or password."));
    }

    /// <summary>
    /// User registration endpoint.
    /// </summary>
    /// <param name="dto">Register dto object.</param>
    /// <returns>JWT, Firstname, Lastname or Bad Request.</returns>
    [HttpPost]
    [EnableRateLimiting("auth")]
    [Produces("application/json")]
    [Consumes("application/json")]
    [ProducesResponseType(typeof(JwtResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(Message), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
    public async Task<ActionResult<JwtResponse>> Register([FromBody] Register dto)
    {
        try
        {
            _ = new MailAddress(dto.Email).Address;
        }
        catch (FormatException)
        {
            return BadRequest(new Message("Email is not valid."));
        }

        if (string.IsNullOrWhiteSpace(dto.Firstname) || string.IsNullOrWhiteSpace(dto.Lastname))
        {
            return BadRequest(new Message("First name and last name are required."));
        }

        if (dto.Password != dto.PasswordConfirmation)
        {
            return BadRequest(new Message("Passwords do not match."));
        }

        var existingUser = await _userManager.FindByEmailAsync(dto.Email);
        if (existingUser != null)
        {
            _logger.LogWarning("Registration attempt for existing user {UserId}", existingUser.Id);
            return BadRequest(new Message("Registration failed. Please check your details and try again."));
        }

        var appUser = new User
        {
            Email = dto.Email.Trim(),
            UserName = dto.Email.Trim(),
            FirstName = dto.Firstname.Trim(),
            LastName = dto.Lastname.Trim(),
            PhoneNumber = string.IsNullOrWhiteSpace(dto.PhoneNumber) ? null : dto.PhoneNumber.Trim(),
            CreatedAt = DateTime.UtcNow
        };
        var result = await _userManager.CreateAsync(appUser, dto.Password);

        if (result.Succeeded)
        {
            _logger.LogInformation("User {UserId} created a new account", appUser.Id);

            var claimsPrincipal = await _signInManager.CreateUserPrincipalAsync(appUser);
            var jwt = IdentityExtensions.GenerateJwt(
                claimsPrincipal.Claims,
                _configuration["JWT:Key"]!,
                _configuration["JWT:Issuer"]!,
                _configuration["JWT:Issuer"]!,
                DateTime.UtcNow.AddDays(_configuration.GetValue("JWT:ExpireDays", 7))
            );
            _logger.LogInformation("WebApi login after registration for user {UserId}", appUser.Id);
            return Ok(new JwtResponse
            {
                Token = jwt,
                Firstname = appUser.FirstName,
                Lastname = appUser.LastName
            });
        }

        var errors = result.Errors.Select(error => error.Description).ToList();
        return BadRequest(new Message { Messages = errors });
    }

    /// <summary>
    /// Gets the authenticated user's profile.
    /// </summary>
    [HttpGet]
    [ActionName("Profile")]
    [Authorize(AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme)]
    [Produces("application/json")]
    [ProducesResponseType(typeof(UserProfile), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(Message), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<UserProfile>> GetProfile()
    {
        var userId = User.GetUserId();
        if (userId == null)
        {
            return Unauthorized();
        }

        var appUser = await _userManager.FindByIdAsync(userId.Value.ToString());
        if (appUser == null || appUser.IsDeleted)
        {
            return NotFound(new Message("User profile not found."));
        }

        var (averageRating, reviewCount) = await _reviewService.GetRatingStatsForUserAsync(appUser.Id, HttpContext.RequestAborted);
        return Ok(MapToUserProfile(appUser, averageRating, reviewCount));
    }

    /// <summary>
    /// Updates the authenticated user's profile.
    /// </summary>
    [HttpPut]
    [ActionName("Profile")]
    [Authorize(AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme)]
    [Produces("application/json")]
    [Consumes("application/json")]
    [ProducesResponseType(typeof(UserProfile), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(Message), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(Message), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<UserProfile>> UpdateProfile([FromBody] UpdateProfileRequest dto)
    {
        var userId = User.GetUserId();
        if (userId == null)
        {
            return Unauthorized();
        }

        var appUser = await _userManager.FindByIdAsync(userId.Value.ToString());
        if (appUser == null || appUser.IsDeleted)
        {
            return NotFound(new Message("User profile not found."));
        }

        var trimmedEmail = dto.Email.Trim();
        var emailChanged = !string.Equals(appUser.Email, trimmedEmail, StringComparison.OrdinalIgnoreCase);
        if (emailChanged)
        {
            var existingWithEmail = await _userManager.FindByEmailAsync(trimmedEmail);
            if (existingWithEmail != null && existingWithEmail.Id != appUser.Id)
            {
                return BadRequest(new Message("Email address is already in use."));
            }

            var setEmailResult = await _userManager.SetEmailAsync(appUser, trimmedEmail);
            if (!setEmailResult.Succeeded)
            {
                return BadRequest(new Message { Messages = setEmailResult.Errors.Select(e => e.Description).ToList() });
            }

            var setUserNameResult = await _userManager.SetUserNameAsync(appUser, trimmedEmail);
            if (!setUserNameResult.Succeeded)
            {
                return BadRequest(new Message { Messages = setUserNameResult.Errors.Select(e => e.Description).ToList() });
            }
        }

        appUser.FirstName = dto.FirstName.Trim();
        appUser.LastName = dto.LastName.Trim();
        appUser.PhoneNumber = string.IsNullOrWhiteSpace(dto.PhoneNumber) ? null : dto.PhoneNumber.Trim();
        appUser.ModifiedAt = DateTime.UtcNow;

        var updateResult = await _userManager.UpdateAsync(appUser);
        if (!updateResult.Succeeded)
        {
            return BadRequest(new Message { Messages = updateResult.Errors.Select(e => e.Description).ToList() });
        }

        var (averageRating, reviewCount) = await _reviewService.GetRatingStatsForUserAsync(appUser.Id, HttpContext.RequestAborted);
        return Ok(MapToUserProfile(appUser, averageRating, reviewCount));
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
    [ProducesResponseType(typeof(Message), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(Message), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
    public async Task<ActionResult<JwtResponse>> ChangePassword([FromBody] ChangePasswordRequest dto)
    {
        var userId = User.GetUserId();
        if (userId == null)
        {
            return Unauthorized();
        }

        var appUser = await _userManager.FindByIdAsync(userId.Value.ToString());
        if (appUser == null || appUser.IsDeleted)
        {
            return NotFound(new Message("User profile not found."));
        }

        var result = await _userManager.ChangePasswordAsync(appUser, dto.CurrentPassword, dto.NewPassword);
        if (!result.Succeeded)
        {
            _logger.LogWarning("Password change failed for user {UserId}", appUser.Id);
            return BadRequest(new Message { Messages = result.Errors.Select(e => e.Description).ToList() });
        }

        appUser.ModifiedAt = DateTime.UtcNow;
        var updateResult = await _userManager.UpdateAsync(appUser);
        if (!updateResult.Succeeded)
        {
            _logger.LogWarning("Failed to update ModifiedAt after password change for user {UserId}", appUser.Id);
        }

        var claimsPrincipal = await _signInManager.CreateUserPrincipalAsync(appUser);
        var jwt = IdentityExtensions.GenerateJwt(
            claimsPrincipal.Claims,
            _configuration["JWT:Key"]!,
            _configuration["JWT:Issuer"]!,
            _configuration["JWT:Issuer"]!,
            DateTime.UtcNow.AddDays(_configuration.GetValue("JWT:ExpireDays", 7))
        );

        _logger.LogInformation("Password changed successfully for user {UserId}", appUser.Id);
        return Ok(new JwtResponse
        {
            Token = jwt,
            Firstname = appUser.FirstName,
            Lastname = appUser.LastName
        });
    }

    /// <summary>
    /// Soft-deletes and anonymizes the authenticated user's account.
    /// </summary>
    [HttpDelete]
    [ActionName("Profile")]
    [Authorize(AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme)]
    [Produces("application/json")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(Message), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> DeleteProfile()
    {
        var userId = User.GetUserId();
        if (userId == null)
        {
            return Unauthorized();
        }

        var appUser = await _userManager.FindByIdAsync(userId.Value.ToString());
        if (appUser == null || appUser.IsDeleted)
        {
            return NotFound(new Message("User profile not found."));
        }

        var anonymizedEmail = $"deleted-{appUser.Id:N}@deleted.invalid";
        var now = DateTime.UtcNow;

        appUser.FirstName = "Deleted";
        appUser.LastName = "User";
        appUser.PhoneNumber = null;
        appUser.PhoneNumberConfirmed = false;
        appUser.EmailConfirmed = false;
        appUser.IsDeleted = true;
        appUser.DeletedAt = now;
        appUser.ModifiedAt = now;
        appUser.LockoutEnabled = true;
        appUser.LockoutEnd = DateTimeOffset.MaxValue;

        var emailResult = await _userManager.SetEmailAsync(appUser, anonymizedEmail);
        if (!emailResult.Succeeded)
        {
            return BadRequest(new Message { Messages = emailResult.Errors.Select(e => e.Description).ToList() });
        }

        var userNameResult = await _userManager.SetUserNameAsync(appUser, anonymizedEmail);
        if (!userNameResult.Succeeded)
        {
            return BadRequest(new Message { Messages = userNameResult.Errors.Select(e => e.Description).ToList() });
        }

        var updateResult = await _userManager.UpdateAsync(appUser);
        if (!updateResult.Succeeded)
        {
            return BadRequest(new Message { Messages = updateResult.Errors.Select(e => e.Description).ToList() });
        }

        await _userManager.UpdateSecurityStampAsync(appUser);

        _logger.LogInformation("User {UserId} soft-deleted and anonymized their account", appUser.Id);
        return NoContent();
    }

    private static UserProfile MapToUserProfile(User user, double? averageRating, int reviewCount) => new()
    {
        FirstName = user.FirstName,
        LastName = user.LastName,
        Email = user.Email ?? string.Empty,
        PhoneNumber = user.PhoneNumber,
        CreatedAt = user.CreatedAt,
        AverageRating = averageRating,
        ReviewCount = reviewCount
    };
}
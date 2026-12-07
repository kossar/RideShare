using Microsoft.AspNetCore.Identity;
using RideShare.API.Configuration;
using RideShare.Application.DTOs.Identity;
using RideShare.Application.Interfaces;
using RideShare.Application.Services;
using RideShare.Domain.Identity;

namespace RideShare.API.Services;

internal sealed class AccountService : IAccountService
{
    private readonly SignInManager<User> _signInManager;
    private readonly UserManager<User> _userManager;
    private readonly ILogger<AccountService> _logger;
    private readonly IConfiguration _configuration;
    private readonly IReviewService _reviewService;
    private readonly IUnitOfWork _unitOfWork;

    public AccountService(
        SignInManager<User> signInManager,
        UserManager<User> userManager,
        ILogger<AccountService> logger,
        IConfiguration configuration,
        IReviewService reviewService,
        IUnitOfWork unitOfWork)
    {
        _signInManager = signInManager;
        _userManager = userManager;
        _logger = logger;
        _configuration = configuration;
        _reviewService = reviewService;
        _unitOfWork = unitOfWork;
    }

    public async Task<AccountResult<JwtResponse>> LoginAsync(Login dto, CancellationToken cancellationToken = default)
    {
        var appUser = await _userManager.FindByEmailAsync(dto.Email);
        if (appUser == null || appUser.IsDeleted)
        {
            _logger.LogWarning("WebApi login failed: user not found or deleted");
            return AccountResult.Unauthorized<JwtResponse>("Invalid email or password.");
        }

        var result = await _signInManager.CheckPasswordSignInAsync(appUser, dto.Password, lockoutOnFailure: true);
        if (result.IsLockedOut)
        {
            _logger.LogWarning("WebApi login blocked: user {UserId} is locked out", appUser.Id);
            return AccountResult.LockedOut<JwtResponse>("Account is temporarily locked due to multiple failed login attempts.");
        }

        if (result.Succeeded)
        {
            var response = await GenerateJwtResponseAsync(appUser);
            _logger.LogInformation("WebApi login succeeded for user {UserId}", appUser.Id);
            return AccountResult.Ok(response);
        }

        _logger.LogWarning("WebApi login failed: bad password for user {UserId}", appUser.Id);
        return AccountResult.Unauthorized<JwtResponse>("Invalid email or password.");
    }

    public async Task<AccountResult<JwtResponse>> RegisterAsync(Register dto, CancellationToken cancellationToken = default)
    {
        var trimmedEmail = dto.Email.Trim();
        var existingUser = await _userManager.FindByEmailAsync(trimmedEmail);
        if (existingUser != null)
        {
            _logger.LogWarning("Registration attempt for existing user {UserId}", existingUser.Id);
            return AccountResult.BadRequest<JwtResponse>("Registration failed. Please check your details and try again.");
        }

        var appUser = new User
        {
            Email = trimmedEmail,
            UserName = trimmedEmail,
            FirstName = dto.Firstname.Trim(),
            LastName = dto.Lastname.Trim(),
            PhoneNumber = string.IsNullOrWhiteSpace(dto.PhoneNumber) ? null : dto.PhoneNumber.Trim(),
            CreatedAt = DateTime.UtcNow
        };

        var result = await _userManager.CreateAsync(appUser, dto.Password);
        if (!result.Succeeded)
        {
            return AccountResult.BadRequest<JwtResponse>(result.Errors.Select(e => e.Description));
        }

        _logger.LogInformation("User {UserId} created a new account", appUser.Id);
        var response = await GenerateJwtResponseAsync(appUser);
        _logger.LogInformation("WebApi login after registration for user {UserId}", appUser.Id);
        return AccountResult.Ok(response);
    }

    public async Task<AccountResult<UserProfile>> GetProfileAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        var appUser = await _userManager.FindByIdAsync(userId.ToString());
        if (appUser == null || appUser.IsDeleted)
        {
            return AccountResult.NotFound<UserProfile>("User profile not found.");
        }

        var (averageRating, reviewCount) = await _reviewService.GetRatingStatsForUserAsync(appUser.Id, cancellationToken);
        return AccountResult.Ok(MapToUserProfile(appUser, averageRating, reviewCount));
    }

    public async Task<AccountResult<UserProfile>> UpdateProfileAsync(
        Guid userId,
        UpdateProfileRequest dto,
        CancellationToken cancellationToken = default)
    {
        var trimmedEmail = dto.Email.Trim();
        List<string>? identityErrors = null;
        User? updatedUser;

        try
        {
            updatedUser = await _unitOfWork.ExecuteInTransactionAsync(async _ =>
            {
                var appUser = await _userManager.FindByIdAsync(userId.ToString());
                if (appUser == null || appUser.IsDeleted)
                {
                    return (User?)null;
                }

                var emailChanged = !string.Equals(appUser.Email, trimmedEmail, StringComparison.OrdinalIgnoreCase);
                if (emailChanged)
                {
                    var existingWithEmail = await _userManager.FindByEmailAsync(trimmedEmail);
                    if (existingWithEmail != null && existingWithEmail.Id != appUser.Id)
                    {
                        identityErrors = ["Email address is already in use."];
                        throw new IdentityRollbackException();
                    }

                    var setEmailResult = await _userManager.SetEmailAsync(appUser, trimmedEmail);
                    if (!setEmailResult.Succeeded)
                    {
                        identityErrors = setEmailResult.Errors.Select(e => e.Description).ToList();
                        throw new IdentityRollbackException();
                    }

                    var setUserNameResult = await _userManager.SetUserNameAsync(appUser, trimmedEmail);
                    if (!setUserNameResult.Succeeded)
                    {
                        identityErrors = setUserNameResult.Errors.Select(e => e.Description).ToList();
                        throw new IdentityRollbackException();
                    }
                }

                appUser.FirstName = dto.FirstName.Trim();
                appUser.LastName = dto.LastName.Trim();
                appUser.PhoneNumber = string.IsNullOrWhiteSpace(dto.PhoneNumber) ? null : dto.PhoneNumber.Trim();
                appUser.ModifiedAt = DateTime.UtcNow;

                var updateResult = await _userManager.UpdateAsync(appUser);
                if (!updateResult.Succeeded)
                {
                    identityErrors = updateResult.Errors.Select(e => e.Description).ToList();
                    throw new IdentityRollbackException();
                }

                return appUser;
            }, cancellationToken);
        }
        catch (IdentityRollbackException)
        {
            return AccountResult.BadRequest<UserProfile>(identityErrors ?? ["Failed to update profile."]);
        }

        if (updatedUser == null)
        {
            return AccountResult.NotFound<UserProfile>("User profile not found.");
        }

        var (averageRating, reviewCount) = await _reviewService.GetRatingStatsForUserAsync(updatedUser.Id, cancellationToken);
        return AccountResult.Ok(MapToUserProfile(updatedUser, averageRating, reviewCount));
    }

    public async Task<AccountResult<JwtResponse>> ChangePasswordAsync(
        Guid userId,
        ChangePasswordRequest dto,
        CancellationToken cancellationToken = default)
    {
        var appUser = await _userManager.FindByIdAsync(userId.ToString());
        if (appUser == null || appUser.IsDeleted)
        {
            return AccountResult.NotFound<JwtResponse>("User profile not found.");
        }

        var result = await _userManager.ChangePasswordAsync(appUser, dto.CurrentPassword, dto.NewPassword);
        if (!result.Succeeded)
        {
            _logger.LogWarning("Password change failed for user {UserId}", appUser.Id);
            return AccountResult.BadRequest<JwtResponse>(result.Errors.Select(e => e.Description));
        }

        appUser.ModifiedAt = DateTime.UtcNow;
        var updateResult = await _userManager.UpdateAsync(appUser);
        if (!updateResult.Succeeded)
        {
            _logger.LogWarning("Failed to update ModifiedAt after password change for user {UserId}", appUser.Id);
        }

        var response = await GenerateJwtResponseAsync(appUser);
        _logger.LogInformation("Password changed successfully for user {UserId}", appUser.Id);
        return AccountResult.Ok(response);
    }

    public async Task<AccountResult<bool>> DeleteProfileAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        List<string>? identityErrors = null;
        bool deleted;
        try
        {
            deleted = await _unitOfWork.ExecuteInTransactionAsync(async _ =>
            {
                var appUser = await _userManager.FindByIdAsync(userId.ToString());
                if (appUser == null || appUser.IsDeleted)
                {
                    return false;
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
                    identityErrors = emailResult.Errors.Select(e => e.Description).ToList();
                    throw new IdentityRollbackException();
                }

                var userNameResult = await _userManager.SetUserNameAsync(appUser, anonymizedEmail);
                if (!userNameResult.Succeeded)
                {
                    identityErrors = userNameResult.Errors.Select(e => e.Description).ToList();
                    throw new IdentityRollbackException();
                }

                var updateResult = await _userManager.UpdateAsync(appUser);
                if (!updateResult.Succeeded)
                {
                    identityErrors = updateResult.Errors.Select(e => e.Description).ToList();
                    throw new IdentityRollbackException();
                }

                var stampResult = await _userManager.UpdateSecurityStampAsync(appUser);
                if (!stampResult.Succeeded)
                {
                    identityErrors = stampResult.Errors.Select(e => e.Description).ToList();
                    throw new IdentityRollbackException();
                }

                await _unitOfWork.SavedAlerts.SoftDeleteByUserIdAsync(appUser.Id, now, cancellationToken);
                await _unitOfWork.SaveChangesAsync(cancellationToken);

                return true;
            }, cancellationToken);
        }
        catch (IdentityRollbackException)
        {
            return AccountResult.BadRequest<bool>(identityErrors ?? ["Failed to delete account."]);
        }

        if (!deleted)
        {
            return AccountResult.NotFound<bool>("User profile not found.");
        }

        _logger.LogInformation("User {UserId} soft-deleted and anonymized their account", userId);
        return AccountResult.Ok(true);
    }

    private async Task<JwtResponse> GenerateJwtResponseAsync(User appUser)
    {
        var claimsPrincipal = await _signInManager.CreateUserPrincipalAsync(appUser);
        var jwt = IdentityExtensions.GenerateJwt(
            claimsPrincipal.Claims,
            _configuration["JWT:Key"]!,
            _configuration["JWT:Issuer"]!,
            _configuration["JWT:Issuer"]!,
            DateTime.UtcNow.AddDays(_configuration.GetValue("JWT:ExpireDays", 7))
        );

        return new JwtResponse
        {
            Token = jwt,
            Firstname = appUser.FirstName,
            Lastname = appUser.LastName
        };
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

    private sealed class IdentityRollbackException : Exception;
}
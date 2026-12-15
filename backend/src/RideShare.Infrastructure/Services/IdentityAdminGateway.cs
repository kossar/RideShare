using Microsoft.AspNetCore.Identity;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Moderation;
using RideShare.Application.Interfaces;
using RideShare.Domain.Identity;

namespace RideShare.Infrastructure.Services;

public class IdentityAdminGateway : IIdentityAdminGateway
{
    private readonly UserManager<User> _userManager;
    private readonly TimeProvider _timeProvider;

    public IdentityAdminGateway(
        UserManager<User> userManager,
        TimeProvider? timeProvider = null)
    {
        _userManager = userManager;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public async Task<ServiceResult<AdminUserModel>> LockUserAsync(
        Guid targetUserId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var user = await _userManager.FindByIdAsync(targetUserId.ToString());
        if (user == null || user.IsDeleted)
        {
            return ServiceResult.NotFound<AdminUserModel>("User not found.");
        }

        cancellationToken.ThrowIfCancellationRequested();
        if (await _userManager.IsInRoleAsync(user, "Admin"))
        {
            return ServiceResult.BadRequest<AdminUserModel>("Cannot lock an Admin account.");
        }

        cancellationToken.ThrowIfCancellationRequested();
        user.LockoutEnabled = true;
        user.LockoutEnd = DateTimeOffset.MaxValue;
        user.ModifiedAt = _timeProvider.GetUtcNow().UtcDateTime;

        var updateResult = await _userManager.UpdateAsync(user);
        if (!updateResult.Succeeded)
        {
            return ServiceResult.BadRequest<AdminUserModel>(ExtractErrors(updateResult, "Failed to update user."));
        }

        cancellationToken.ThrowIfCancellationRequested();
        var stampResult = await _userManager.UpdateSecurityStampAsync(user);
        if (!stampResult.Succeeded)
        {
            return ServiceResult.BadRequest<AdminUserModel>(ExtractErrors(stampResult, "Failed to update security stamp."));
        }

        return ServiceResult.Ok(MapToAdminUserModel(user, isLockedOut: true, isAdmin: false));
    }

    public async Task<ServiceResult<AdminUserModel>> UnlockUserAsync(
        Guid targetUserId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var user = await _userManager.FindByIdAsync(targetUserId.ToString());
        if (user == null || user.IsDeleted)
        {
            return ServiceResult.NotFound<AdminUserModel>("User not found.");
        }

        cancellationToken.ThrowIfCancellationRequested();
        user.LockoutEnd = null;
        user.AccessFailedCount = 0;
        user.ModifiedAt = _timeProvider.GetUtcNow().UtcDateTime;

        var updateResult = await _userManager.UpdateAsync(user);
        if (!updateResult.Succeeded)
        {
            return ServiceResult.BadRequest<AdminUserModel>(ExtractErrors(updateResult, "Failed to unlock user."));
        }

        cancellationToken.ThrowIfCancellationRequested();
        var isAdmin = await _userManager.IsInRoleAsync(user, "Admin");
        return ServiceResult.Ok(MapToAdminUserModel(user, isLockedOut: false, isAdmin: isAdmin));
    }

    public async Task<ServiceResult<AdminUserModel>> GetAdminUserAsync(
        Guid targetUserId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var user = await _userManager.FindByIdAsync(targetUserId.ToString());
        if (user == null || user.IsDeleted)
        {
            return ServiceResult.NotFound<AdminUserModel>("User not found.");
        }

        cancellationToken.ThrowIfCancellationRequested();
        var isAdmin = await _userManager.IsInRoleAsync(user, "Admin");
        var now = _timeProvider.GetUtcNow();
        var isLockedOut = user.LockoutEnabled && user.LockoutEnd.HasValue && user.LockoutEnd.Value > now;
        return ServiceResult.Ok(MapToAdminUserModel(user, isLockedOut: isLockedOut, isAdmin: isAdmin));
    }

    private static AdminUserModel MapToAdminUserModel(User user, bool isLockedOut, bool isAdmin) =>
        new()
        {
            Id = user.Id,
            FirstName = user.FirstName,
            LastName = user.LastName,
            Email = user.Email ?? string.Empty,
            PhoneNumber = user.PhoneNumber,
            IsLockedOut = isLockedOut,
            IsAdmin = isAdmin,
            NoShowCooldownUntilUtc = user.NoShowCooldownUntilUtc,
            CreatedAt = user.CreatedAt
        };

    private static string[] ExtractErrors(IdentityResult result, string fallback)
    {
        var errors = result.Errors
            .Select(e => e.Description)
            .Where(d => !string.IsNullOrWhiteSpace(d))
            .ToArray();
        return errors.Length > 0 ? errors : [fallback];
    }
}
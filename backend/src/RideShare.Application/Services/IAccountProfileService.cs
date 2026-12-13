using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Identity;

namespace RideShare.Application.Services;

public interface IAccountProfileService
{
    Task<ServiceResult<UserProfile>> GetProfileAsync(
        Guid userId,
        CancellationToken cancellationToken = default);

    Task<ServiceResult<UserProfile>> UpdateProfileAsync(
        Guid userId,
        UpdateProfileRequest dto,
        string? userAgent = null,
        Guid? currentSessionId = null,
        CancellationToken cancellationToken = default);

    Task<ServiceResult<JwtResponse>> ChangePasswordAsync(
        Guid userId,
        ChangePasswordRequest dto,
        string? userAgent = null,
        Guid? currentSessionId = null,
        CancellationToken cancellationToken = default);
}
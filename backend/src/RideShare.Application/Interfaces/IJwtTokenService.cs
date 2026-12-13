using RideShare.Application.DTOs.Identity;

namespace RideShare.Application.Interfaces;

/// <summary>
/// Abstracts JWT access-token generation and refresh-token encoding, hashing, and lifetime policy.
/// </summary>
public interface IJwtTokenService
{
    Task<JwtResponse> GenerateJwtResponseAsync(
        Guid userId,
        Guid sessionFamilyId,
        string rawRefreshToken,
        CancellationToken cancellationToken = default);

    string GenerateRefreshToken();
    string HashRefreshToken(string rawToken);
    DateTime GetRefreshTokenExpirationUtc(DateTime utcNow);
    TimeSpan GetRefreshGraceWindow();
}
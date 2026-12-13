using System.Security.Claims;
using RideShare.Application.Common;

namespace RideShare.API.Configuration;

/// <summary>
/// Helpers for reading user claims from an authenticated <see cref="ClaimsPrincipal"/>.
/// </summary>
public static class IdentityExtensions
{
    /// <summary>
    /// Claim type used to store the current login session family identifier.
    /// </summary>
    public const string SessionIdClaimType = AuthClaimTypes.SessionId;

    /// <summary>
    /// Extracts the authenticated user's GUID from their claims principal, or <c>null</c> if unauthenticated.
    /// </summary>
    public static Guid? GetUserId(this ClaimsPrincipal user)
    {
        var userId = user.Claims.FirstOrDefault(c => c.Type == ClaimTypes.NameIdentifier)?.Value;
        return Guid.TryParse(userId, out var parsed) ? parsed : null;
    }

    /// <summary>
    /// Extracts the current session family GUID from the authenticated user's claims, or <c>null</c> if absent.
    /// </summary>
    public static Guid? GetSessionId(this ClaimsPrincipal user)
    {
        var sessionId = user.Claims.FirstOrDefault(c => c.Type == SessionIdClaimType)?.Value;
        return Guid.TryParse(sessionId, out var parsed) ? parsed : null;
    }
}
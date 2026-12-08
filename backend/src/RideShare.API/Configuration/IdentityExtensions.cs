using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Microsoft.IdentityModel.Tokens;

namespace RideShare.API.Configuration;

/// <summary>
/// Helpers for reading user claims and issuing JWT access tokens.
/// </summary>
public static class IdentityExtensions
{
    /// <summary>
    /// Claim type used to store the current login session family identifier.
    /// </summary>
    public const string SessionIdClaimType = "session_id";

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

    /// <summary>
    /// Generates a signed HMAC-SHA256 JWT token.
    /// </summary>
    public static string GenerateJwt(
        IEnumerable<Claim> claims,
        string key,
        string issuer,
        string audience,
        DateTime expirationDateTime)
    {
        var signingKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(key));
        var signingCredentials = new SigningCredentials(signingKey, SecurityAlgorithms.HmacSha256);
        var token = new JwtSecurityToken(
            issuer,
            audience,
            claims,
            expires: expirationDateTime,
            signingCredentials: signingCredentials
        );

        return new JwtSecurityTokenHandler().WriteToken(token);
    }
}
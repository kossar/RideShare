using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using RideShare.Application.Common;
using RideShare.Application.DTOs.Identity;
using RideShare.Application.Interfaces;
using RideShare.Domain.Identity;

namespace RideShare.Infrastructure.Services;

public sealed class JwtTokenService : IJwtTokenService
{
    private readonly SignInManager<User> _signInManager;
    private readonly UserManager<User> _userManager;
    private readonly JwtOptions _jwtOptions;
    private readonly TimeProvider _timeProvider;

    public JwtTokenService(
        SignInManager<User> signInManager,
        UserManager<User> userManager,
        IOptions<JwtOptions> jwtOptions,
        TimeProvider? timeProvider = null)
    {
        _signInManager = signInManager;
        _userManager = userManager;
        _jwtOptions = jwtOptions.Value;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public async Task<JwtResponse> GenerateJwtResponseAsync(
        Guid userId,
        Guid sessionFamilyId,
        string rawRefreshToken,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var user = await _userManager.FindByIdAsync(userId.ToString())
            ?? throw new InvalidOperationException($"User {userId} was not found for JWT issuance.");

        var claimsPrincipal = await _signInManager.CreateUserPrincipalAsync(user);
        var claims = claimsPrincipal.Claims
            .Where(c => c.Type != AuthClaimTypes.SessionId)
            .Append(new Claim(AuthClaimTypes.SessionId, sessionFamilyId.ToString()));

        var roleClaimType = _userManager.Options.ClaimsIdentity.RoleClaimType;
        var roles = claimsPrincipal.Claims
            .Where(c => c.Type == roleClaimType
                || c.Type == ClaimTypes.Role
                || string.Equals(c.Type, "role", StringComparison.OrdinalIgnoreCase))
            .Select(c => c.Value)
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        var expiresAt = _timeProvider.GetUtcNow().UtcDateTime
            .AddMinutes(_jwtOptions.ResolveAccessTokenExpireMinutes());
        var audience = string.IsNullOrWhiteSpace(_jwtOptions.Audience)
            ? _jwtOptions.Issuer
            : _jwtOptions.Audience;
        var jwt = GenerateJwt(
            claims,
            _jwtOptions.Key,
            _jwtOptions.Issuer,
            audience,
            expiresAt);

        return new JwtResponse
        {
            Token = jwt,
            RefreshToken = rawRefreshToken,
            ExpiresAt = expiresAt,
            UserId = user.Id,
            FirstName = user.FirstName,
            LastName = user.LastName,
            Roles = roles
        };
    }

    public string GenerateRefreshToken()
    {
        var bytes = RandomNumberGenerator.GetBytes(64);
        return WebEncoders.Base64UrlEncode(bytes);
    }

    public string HashRefreshToken(string rawToken)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(rawToken));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }

    public DateTime GetRefreshTokenExpirationUtc(DateTime utcNow) =>
        utcNow.AddDays(_jwtOptions.ResolveRefreshTokenExpireDays());

    public TimeSpan GetRefreshGraceWindow() =>
        _jwtOptions.ResolveRefreshGraceWindow();

    private static string GenerateJwt(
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
            signingCredentials: signingCredentials);

        return new JwtSecurityTokenHandler().WriteToken(token);
    }
}
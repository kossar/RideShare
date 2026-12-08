using FluentAssertions;
using RideShare.Application.DTOs.Identity;
using RideShare.Application.Validators;
using Xunit;

namespace RideShare.UnitTests;

public class RefreshTokenValidatorTests
{
    private readonly RefreshTokenRequestValidator _refreshValidator = new();
    private readonly LogoutRequestValidator _logoutValidator = new();

    [Fact]
    public void RefreshTokenRequest_ValidatesRequiredAndMaxLengths()
    {
        _refreshValidator.Validate(new RefreshTokenRequest { RefreshToken = "" }).IsValid.Should().BeFalse();
        _refreshValidator.Validate(new RefreshTokenRequest { RefreshToken = new string('a', 513) }).IsValid.Should().BeFalse();
        _refreshValidator.Validate(new RefreshTokenRequest
        {
            RefreshToken = "valid-token",
            DeviceName = new string('d', 257)
        }).IsValid.Should().BeFalse();

        _refreshValidator.Validate(new RefreshTokenRequest
        {
            RefreshToken = "valid-token",
            DeviceName = "Chrome on Windows"
        }).IsValid.Should().BeTrue();
    }

    [Fact]
    public void LogoutRequest_AllowsNullOrValidTokenAndRejectsOversizedToken()
    {
        _logoutValidator.Validate(new LogoutRequest { RefreshToken = null }).IsValid.Should().BeTrue();
        _logoutValidator.Validate(new LogoutRequest { RefreshToken = "valid-token" }).IsValid.Should().BeTrue();
        _logoutValidator.Validate(new LogoutRequest { RefreshToken = new string('x', 513) }).IsValid.Should().BeFalse();
    }
}
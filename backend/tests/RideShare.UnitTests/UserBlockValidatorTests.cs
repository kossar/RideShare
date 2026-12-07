using FluentAssertions;
using RideShare.Application.DTOs.Identity;
using RideShare.Application.Validators;
using Xunit;

namespace RideShare.UnitTests;

public class UserBlockValidatorTests
{
    private readonly CreateUserBlockRequestValidator _validator = new();

    [Fact]
    public void CreateUserBlock_RejectsEmptyBlockedUserId()
    {
        var result = _validator.Validate(new CreateUserBlockRequest { BlockedUserId = Guid.Empty });
        result.IsValid.Should().BeFalse();
    }

    [Fact]
    public void CreateUserBlock_AcceptsNonEmptyBlockedUserId()
    {
        var result = _validator.Validate(new CreateUserBlockRequest { BlockedUserId = Guid.NewGuid() });
        result.IsValid.Should().BeTrue();
    }
}
using FluentAssertions;
using RideShare.Application.DTOs.Identity;
using RideShare.Application.Validators;
using Xunit;

namespace RideShare.UnitTests;

public class ChangePasswordRequestValidatorTests
{
    private readonly ChangePasswordRequestValidator _validator = new();

    [Fact]
    public void Validate_ValidRequest_Succeeds()
    {
        var request = new ChangePasswordRequest
        {
            CurrentPassword = "OldPassword1!",
            NewPassword = "NewPassword2!",
            ConfirmNewPassword = "NewPassword2!"
        };

        var result = _validator.Validate(request);

        result.IsValid.Should().BeTrue();
    }

    [Fact]
    public void Validate_OptionalDeviceName_AllowsNullOrValidLengthAndRejectsOver256Chars()
    {
        var withDevice = new ChangePasswordRequest
        {
            CurrentPassword = "OldPassword1!",
            NewPassword = "NewPassword2!",
            ConfirmNewPassword = "NewPassword2!",
            DeviceName = "iPhone 16 Pro"
        };
        _validator.Validate(withDevice).IsValid.Should().BeTrue();

        var withMaxDevice = new ChangePasswordRequest
        {
            CurrentPassword = "OldPassword1!",
            NewPassword = "NewPassword2!",
            ConfirmNewPassword = "NewPassword2!",
            DeviceName = new string('d', 256)
        };
        _validator.Validate(withMaxDevice).IsValid.Should().BeTrue();

        var withTooLongDevice = new ChangePasswordRequest
        {
            CurrentPassword = "OldPassword1!",
            NewPassword = "NewPassword2!",
            ConfirmNewPassword = "NewPassword2!",
            DeviceName = new string('d', 257)
        };
        var invalidResult = _validator.Validate(withTooLongDevice);
        invalidResult.IsValid.Should().BeFalse();
        invalidResult.Errors.Should().Contain(e => e.PropertyName == nameof(ChangePasswordRequest.DeviceName));
    }

    [Fact]
    public void Validate_MinimumLengthBoundaryOfEightCharacters_Succeeds()
    {
        var request = new ChangePasswordRequest
        {
            CurrentPassword = "OldPassword1!",
            NewPassword = "Abcd1234",
            ConfirmNewPassword = "Abcd1234"
        };

        var result = _validator.Validate(request);

        result.IsValid.Should().BeTrue();
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Validate_EmptyCurrentPassword_Fails(string currentPassword)
    {
        var request = new ChangePasswordRequest
        {
            CurrentPassword = currentPassword,
            NewPassword = "NewPassword2!",
            ConfirmNewPassword = "NewPassword2!"
        };

        var result = _validator.Validate(request);

        result.IsValid.Should().BeFalse();
        result.Errors.Should().Contain(e => e.PropertyName == nameof(ChangePasswordRequest.CurrentPassword));
    }

    [Theory]
    [InlineData("")]
    [InlineData("short")]
    [InlineData("1234567")]
    public void Validate_EmptyOrShortNewPassword_Fails(string newPassword)
    {
        var request = new ChangePasswordRequest
        {
            CurrentPassword = "OldPassword1!",
            NewPassword = newPassword,
            ConfirmNewPassword = newPassword
        };

        var result = _validator.Validate(request);

        result.IsValid.Should().BeFalse();
        result.Errors.Should().Contain(e => e.PropertyName == nameof(ChangePasswordRequest.NewPassword));
    }

    [Fact]
    public void Validate_NewPasswordSameAsCurrentPassword_FailsWithExpectedMessage()
    {
        var request = new ChangePasswordRequest
        {
            CurrentPassword = "SamePassword1!",
            NewPassword = "SamePassword1!",
            ConfirmNewPassword = "SamePassword1!"
        };

        var result = _validator.Validate(request);

        result.IsValid.Should().BeFalse();
        result.Errors.Should().Contain(e =>
            e.PropertyName == nameof(ChangePasswordRequest.NewPassword) &&
            e.ErrorMessage == "New password must be different from the current password.");
    }

    [Theory]
    [InlineData("", "NewPassword2!")]
    [InlineData("Mismatch2!", "NewPassword2!")]
    public void Validate_MismatchedOrEmptyConfirmation_Fails(string confirmPassword, string newPassword)
    {
        var request = new ChangePasswordRequest
        {
            CurrentPassword = "OldPassword1!",
            NewPassword = newPassword,
            ConfirmNewPassword = confirmPassword
        };

        var result = _validator.Validate(request);

        result.IsValid.Should().BeFalse();
        result.Errors.Should().Contain(e =>
            e.PropertyName == nameof(ChangePasswordRequest.ConfirmNewPassword));
    }

    [Fact]
    public void Validate_MismatchedConfirmation_ReturnsExpectedMessage()
    {
        var request = new ChangePasswordRequest
        {
            CurrentPassword = "OldPassword1!",
            NewPassword = "NewPassword2!",
            ConfirmNewPassword = "DifferentPassword2!"
        };

        var result = _validator.Validate(request);

        result.IsValid.Should().BeFalse();
        result.Errors.Should().Contain(e =>
            e.PropertyName == nameof(ChangePasswordRequest.ConfirmNewPassword) &&
            e.ErrorMessage == "Passwords do not match.");
    }

    [Fact]
    public void Validate_MaximumLengthBoundaryOf128Characters_Succeeds()
    {
        var maxCurrent = "Old1" + new string('a', 124);
        var maxNew = "New1" + new string('b', 124);
        var request = new ChangePasswordRequest
        {
            CurrentPassword = maxCurrent,
            NewPassword = maxNew,
            ConfirmNewPassword = maxNew
        };

        var result = _validator.Validate(request);

        result.IsValid.Should().BeTrue();
    }

    [Fact]
    public void Validate_CurrentPasswordExceeding128Characters_Fails()
    {
        var request = new ChangePasswordRequest
        {
            CurrentPassword = new string('a', 129),
            NewPassword = "NewPassword2!",
            ConfirmNewPassword = "NewPassword2!"
        };

        var result = _validator.Validate(request);

        result.IsValid.Should().BeFalse();
        result.Errors.Should().Contain(e =>
            e.PropertyName == nameof(ChangePasswordRequest.CurrentPassword) &&
            e.ErrorCode == "MaximumLengthValidator");
    }

    [Fact]
    public void Validate_NewPasswordAndConfirmationExceeding128Characters_Fail()
    {
        var overMax = new string('b', 129);
        var bothOverResult = _validator.Validate(new ChangePasswordRequest
        {
            CurrentPassword = "OldPassword1!",
            NewPassword = overMax,
            ConfirmNewPassword = overMax
        });

        bothOverResult.IsValid.Should().BeFalse();
        bothOverResult.Errors.Should().Contain(e =>
            e.PropertyName == nameof(ChangePasswordRequest.NewPassword) &&
            e.ErrorCode == "MaximumLengthValidator");
        bothOverResult.Errors.Should().Contain(e =>
            e.PropertyName == nameof(ChangePasswordRequest.ConfirmNewPassword) &&
            e.ErrorCode == "MaximumLengthValidator");

        var confirmationOnlyOverResult = _validator.Validate(new ChangePasswordRequest
        {
            CurrentPassword = "OldPassword1!",
            NewPassword = "NewPassword2!",
            ConfirmNewPassword = overMax
        });

        confirmationOnlyOverResult.IsValid.Should().BeFalse();
        confirmationOnlyOverResult.Errors.Should().Contain(e =>
            e.PropertyName == nameof(ChangePasswordRequest.ConfirmNewPassword) &&
            e.ErrorCode == "MaximumLengthValidator");
    }
}
using FluentAssertions;
using RideShare.Application.DTOs.Device;
using RideShare.Application.DTOs.Notification;
using RideShare.Application.Validators;
using Xunit;

namespace RideShare.UnitTests;

public class NotificationPreferencesAndDeviceValidatorTests
{
    private readonly UpdateNotificationPreferencesRequestValidator _preferencesValidator = new();
    private readonly RegisterDeviceRequestValidator _deviceValidator = new();

    [Fact]
    public void UpdatePreferences_ShouldPass_ForValidUniqueTypes()
    {
        var request = new UpdateNotificationPreferencesRequest
        {
            Preferences =
            [
                new NotificationPreferenceItemRequest
                {
                    Type = "OfferReceived",
                    EmailEnabled = true,
                    PushEnabled = false,
                    InAppEnabled = true
                },
                new NotificationPreferenceItemRequest
                {
                    Type = "chatmessagereceived",
                    EmailEnabled = false,
                    PushEnabled = true,
                    InAppEnabled = true
                }
            ]
        };

        var result = _preferencesValidator.Validate(request);
        result.IsValid.Should().BeTrue();
    }

    [Fact]
    public void UpdatePreferences_ShouldFail_WhenEmpty()
    {
        var request = new UpdateNotificationPreferencesRequest
        {
            Preferences = []
        };

        var result = _preferencesValidator.Validate(request);
        result.IsValid.Should().BeFalse();
    }

    [Theory]
    [InlineData("")]
    [InlineData("UnknownType")]
    [InlineData("0")]
    [InlineData("999")]
    public void UpdatePreferences_ShouldFail_ForInvalidNotificationType(string invalidType)
    {
        var request = new UpdateNotificationPreferencesRequest
        {
            Preferences =
            [
                new NotificationPreferenceItemRequest
                {
                    Type = invalidType,
                    EmailEnabled = true,
                    PushEnabled = true,
                    InAppEnabled = true
                }
            ]
        };

        var result = _preferencesValidator.Validate(request);
        result.IsValid.Should().BeFalse();
    }

    [Fact]
    public void UpdatePreferences_ShouldFail_ForDuplicateTypesIgnoringCase()
    {
        var request = new UpdateNotificationPreferencesRequest
        {
            Preferences =
            [
                new NotificationPreferenceItemRequest { Type = "OfferReceived", EmailEnabled = true, PushEnabled = true, InAppEnabled = true },
                new NotificationPreferenceItemRequest { Type = "offerreceived", EmailEnabled = false, PushEnabled = false, InAppEnabled = true }
            ]
        };

        var result = _preferencesValidator.Validate(request);
        result.IsValid.Should().BeFalse();
    }

    [Theory]
    [InlineData("iOS", "apns-token-123", "iPhone 15")]
    [InlineData("Android", "fcm-token-456", "Pixel 9")]
    [InlineData("web", "web-push-endpoint-789", null)]
    public void RegisterDevice_ShouldPass_ForValidPayloads(string platform, string pushToken, string? deviceName)
    {
        var request = new RegisterDeviceRequest
        {
            Platform = platform,
            PushToken = pushToken,
            DeviceName = deviceName
        };

        var result = _deviceValidator.Validate(request);
        result.IsValid.Should().BeTrue();
    }

    [Theory]
    [InlineData("WindowsPhone", "token-123")]
    [InlineData("0", "token-123")]
    [InlineData("", "token-123")]
    [InlineData("iOS", "")]
    [InlineData("Android", "   ")]
    public void RegisterDevice_ShouldFail_ForInvalidPlatformOrToken(string platform, string pushToken)
    {
        var request = new RegisterDeviceRequest
        {
            Platform = platform,
            PushToken = pushToken
        };

        var result = _deviceValidator.Validate(request);
        result.IsValid.Should().BeFalse();
    }

    [Fact]
    public void RegisterDevice_ShouldFail_WhenTokenOrDeviceNameExceedsMaxLength()
    {
        var request = new RegisterDeviceRequest
        {
            Platform = "Android",
            PushToken = new string('a', 513),
            DeviceName = new string('b', 257)
        };

        var result = _deviceValidator.Validate(request);
        result.IsValid.Should().BeFalse();
        result.Errors.Should().HaveCount(2);
    }
}
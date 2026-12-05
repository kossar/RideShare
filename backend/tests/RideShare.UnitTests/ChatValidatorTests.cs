using FluentAssertions;
using RideShare.Application.DTOs.Transport;
using RideShare.Application.Validators;
using Xunit;

namespace RideShare.UnitTests;

public class ChatValidatorTests
{
    private readonly SendChatMessageRequestValidator _validator = new();

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\t\r\n")]
    public void SendChatMessage_RejectsEmptyOrWhitespace(string content)
    {
        var result = _validator.Validate(new SendChatMessageRequest { Content = content });
        result.IsValid.Should().BeFalse();
    }

    [Fact]
    public void SendChatMessage_AcceptsValidMessageUpToMaxLength()
    {
        var result = _validator.Validate(new SendChatMessageRequest
        {
            Content = new string('a', SendChatMessageRequestValidator.MaxMessageLength)
        });
        result.IsValid.Should().BeTrue();
    }

    [Fact]
    public void SendChatMessage_RejectsMessageOverMaxLength()
    {
        var result = _validator.Validate(new SendChatMessageRequest
        {
            Content = new string('a', SendChatMessageRequestValidator.MaxMessageLength + 1)
        });
        result.IsValid.Should().BeFalse();
    }
}
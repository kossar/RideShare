using FluentAssertions;
using RideShare.Application.DTOs.Moderation;
using RideShare.Application.Validators;
using Xunit;

namespace RideShare.UnitTests;

public class ReportValidatorTests
{
    private readonly CreateReportRequestValidator _createValidator = new();
    private readonly ResolveReportRequestValidator _resolveValidator = new();

    [Fact]
    public void CreateReport_RequiresTargetUserOrAd()
    {
        var result = _createValidator.Validate(new CreateReportRequest { Reason = "Spam" });
        result.IsValid.Should().BeFalse();
    }

    [Fact]
    public void CreateReport_RequiresValidAdTypeWhenTargetAdIdSet()
    {
        var result = _createValidator.Validate(new CreateReportRequest
        {
            TargetAdId = Guid.NewGuid(),
            TargetAdType = "Unknown",
            Reason = "Abusive"
        });
        result.IsValid.Should().BeFalse();
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void CreateReport_RejectsEmptyReason(string reason)
    {
        var result = _createValidator.Validate(new CreateReportRequest
        {
            TargetUserId = Guid.NewGuid(),
            Reason = reason
        });
        result.IsValid.Should().BeFalse();
    }

    [Fact]
    public void CreateReport_AcceptsValidAdReport()
    {
        var result = _createValidator.Validate(new CreateReportRequest
        {
            TargetAdId = Guid.NewGuid(),
            TargetAdType = "Offer",
            Reason = "Suspicious pricing"
        });
        result.IsValid.Should().BeTrue();
    }

    [Theory]
    [InlineData("Resolved", true)]
    [InlineData("Dismissed", true)]
    [InlineData("Open", false)]
    [InlineData("Invalid", false)]
    public void ResolveReport_ValidatesStatus(string status, bool expectedValid)
    {
        var result = _resolveValidator.Validate(new ResolveReportRequest { Status = status });
        result.IsValid.Should().Be(expectedValid);
    }
}
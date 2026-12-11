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
        var result = _createValidator.Validate(new CreateReportRequest { Category = "SpamScam", Reason = "Spam" });
        result.IsValid.Should().BeFalse();
    }

    [Fact]
    public void CreateReport_RequiresValidAdTypeWhenTargetAdIdSet()
    {
        var result = _createValidator.Validate(new CreateReportRequest
        {
            TargetAdId = Guid.NewGuid(),
            TargetAdType = "Unknown",
            Category = "Harassment",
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
            Category = "Other",
            Reason = reason
        });
        result.IsValid.Should().BeFalse();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("InvalidCategory")]
    [InlineData("0")]
    public void CreateReport_RejectsMissingOrInvalidCategory(string? category)
    {
        var result = _createValidator.Validate(new CreateReportRequest
        {
            TargetUserId = Guid.NewGuid(),
            Category = category!,
            Reason = "Valid reason"
        });
        result.IsValid.Should().BeFalse();
    }

    [Theory]
    [InlineData("Harassment")]
    [InlineData("UnsafeBehavior")]
    [InlineData("SpamScam")]
    [InlineData("NoShow")]
    [InlineData("Other")]
    public void CreateReport_AcceptsAllStructuredCategories(string category)
    {
        var result = _createValidator.Validate(new CreateReportRequest
        {
            TargetUserId = Guid.NewGuid(),
            Category = category,
            Reason = "Valid reason"
        });
        result.IsValid.Should().BeTrue();
    }

    [Fact]
    public void CreateReport_AcceptsValidAdReport()
    {
        var result = _createValidator.Validate(new CreateReportRequest
        {
            TargetAdId = Guid.NewGuid(),
            TargetAdType = "Offer",
            Category = "SpamScam",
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
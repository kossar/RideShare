using FluentAssertions;
using RideShare.Application.DTOs.Alert;
using RideShare.Application.Services;
using RideShare.Application.Validators;
using Xunit;

namespace RideShare.UnitTests;

public class SavedAlertValidatorTests
{
    private readonly CreateSavedAlertRequestValidator _validator = new();

    [Theory]
    [InlineData("Offer")]
    [InlineData("Need")]
    [InlineData("Any")]
    [InlineData("offer")]
    public void ValidRequest_ShouldPass(string adType)
    {
        var request = new CreateSavedAlertRequest
        {
            AdType = adType,
            OriginCity = "Tallinn",
            DestinationCity = "Tartu",
            FromDate = new DateTime(2027, 5, 1, 0, 0, 0, DateTimeKind.Utc),
            ToDate = new DateTime(2027, 5, 5, 0, 0, 0, DateTimeKind.Utc),
            MaxPrice = 15m,
            MinSeats = 2
        };

        _validator.Validate(request).IsValid.Should().BeTrue();
    }

    [Fact]
    public void RequestWithOnlyOriginCity_ShouldPass()
    {
        var request = new CreateSavedAlertRequest
        {
            AdType = "Offer",
            OriginCity = "Tallinn"
        };

        _validator.Validate(request).IsValid.Should().BeTrue();
    }

    [Fact]
    public void RequestWithoutOriginOrDestination_ShouldFail()
    {
        var request = new CreateSavedAlertRequest
        {
            AdType = "Offer",
            OriginCity = "   ",
            DestinationCity = null
        };

        _validator.Validate(request).IsValid.Should().BeFalse();
    }

    [Theory]
    [InlineData("")]
    [InlineData("Invalid")]
    public void InvalidAdType_ShouldFail(string adType)
    {
        var request = new CreateSavedAlertRequest
        {
            AdType = adType,
            OriginCity = "Tallinn"
        };

        _validator.Validate(request).IsValid.Should().BeFalse();
    }

    [Fact]
    public void InvalidPriceSeatsAndDates_ShouldFail()
    {
        var request = new CreateSavedAlertRequest
        {
            AdType = "Offer",
            OriginCity = "Tallinn",
            MaxPrice = -1m,
            MinSeats = 0,
            FromDate = new DateTime(2027, 5, 10, 0, 0, 0, DateTimeKind.Utc),
            ToDate = new DateTime(2027, 5, 5, 0, 0, 0, DateTimeKind.Utc)
        };

        var result = _validator.Validate(request);
        result.IsValid.Should().BeFalse();
        result.Errors.Should().HaveCountGreaterThanOrEqualTo(3);
    }

    [Fact]
    public void MatchingHelpers_HandleCaseInsensitiveCitiesAndDateOnlyUpperBound()
    {
        SavedAlertService.MatchesCity("Tallinn, Estonia", "tallinn").Should().BeTrue();
        SavedAlertService.MatchesCity("Tartu", "Tallinn").Should().BeFalse();
        SavedAlertService.MatchesCity("Tartu", null).Should().BeTrue();

        var fromDate = new DateTimeOffset(2027, 5, 10, 0, 0, 0, TimeSpan.Zero);
        var toDate = new DateTimeOffset(2027, 5, 12, 0, 0, 0, TimeSpan.Zero);
        SavedAlertService.MatchesDateRange(
            new DateTime(2027, 5, 12, 18, 30, 0, DateTimeKind.Utc),
            fromDate,
            toDate,
            isToDateOnly: true).Should().BeTrue();
        SavedAlertService.MatchesDateRange(
            new DateTime(2027, 5, 13, 0, 0, 0, DateTimeKind.Utc),
            fromDate,
            toDate,
            isToDateOnly: true).Should().BeFalse();

        // Explicit UTC midnight is NOT extended by 24 hours
        SavedAlertService.MatchesDateRange(
            new DateTime(2027, 5, 12, 18, 30, 0, DateTimeKind.Utc),
            fromDate,
            toDate,
            isToDateOnly: false).Should().BeFalse();
    }
}
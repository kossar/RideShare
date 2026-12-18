using FluentAssertions;
using RideShare.Application.DTOs.Alert;
using RideShare.Application.Services;
using RideShare.Application.Validators;
using RideShare.Domain.Enums;
using Xunit;

namespace RideShare.UnitTests;

public class SavedAlertValidatorTests
{
    private readonly CreateSavedAlertRequestValidator _validator = new();
    private readonly UpdateSavedAlertRequestValidator _updateValidator = new();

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

        // Explicit UTC+0 midnight is treated uniformly as a whole 24-hour day
        SavedAlertService.MatchesDateRange(
            new DateTime(2027, 5, 12, 18, 30, 0, DateTimeKind.Utc),
            fromDate,
            toDate,
            isToDateOnly: false).Should().BeTrue();

        // Non-midnight timestamp is treated as an exact inclusive instant
        var exactToDate = new DateTimeOffset(2027, 5, 12, 12, 0, 0, TimeSpan.Zero);
        SavedAlertService.MatchesDateRange(
            new DateTime(2027, 5, 12, 18, 30, 0, DateTimeKind.Utc),
            fromDate,
            exactToDate,
            isToDateOnly: false).Should().BeFalse();
    }

    [Fact]
    public void PreferencesValidation_AcceptsValidLuggageAndRejectsInvalidLuggage_ForCreateAndUpdate()
    {
        var validCreate = new CreateSavedAlertRequest
        {
            AdType = "Offer",
            OriginCity = "Tallinn",
            LuggageSize = "Medium",
            PetsAllowed = true,
            SmokingAllowed = false,
            FlexiblePickup = true
        };
        _validator.Validate(validCreate).IsValid.Should().BeTrue();

        var validUpdate = new UpdateSavedAlertRequest
        {
            AdType = "Any",
            DestinationCity = "Tartu",
            LuggageSize = "Large",
            PetsAllowed = false,
            SmokingAllowed = false,
            FlexiblePickup = false
        };
        _updateValidator.Validate(validUpdate).IsValid.Should().BeTrue();

        var invalidCreate = new CreateSavedAlertRequest
        {
            AdType = "Offer",
            OriginCity = "Tallinn",
            LuggageSize = "Huge"
        };
        _validator.Validate(invalidCreate).IsValid.Should().BeFalse();

        var invalidUpdate = new UpdateSavedAlertRequest
        {
            AdType = "Offer",
            OriginCity = "Tallinn",
            LuggageSize = "2"
        };
        _updateValidator.Validate(invalidUpdate).IsValid.Should().BeFalse();
    }

    [Fact]
    public void MatchesPreferences_AppliesMinimumLuggageForOffersAndExactMatchForNeeds()
    {
        SavedAlertService.MatchesPreferences(
            EAlertAdType.Offer,
            ELuggageSize.Large,
            true,
            false,
            true,
            ELuggageSize.Medium,
            true,
            false,
            true).Should().BeTrue();

        SavedAlertService.MatchesPreferences(
            EAlertAdType.Offer,
            ELuggageSize.Small,
            true,
            false,
            true,
            ELuggageSize.Medium,
            true,
            false,
            true).Should().BeFalse();

        SavedAlertService.MatchesPreferences(
            EAlertAdType.Need,
            ELuggageSize.Large,
            true,
            false,
            true,
            ELuggageSize.Medium,
            true,
            false,
            true).Should().BeFalse();

        SavedAlertService.MatchesPreferences(
            EAlertAdType.Need,
            ELuggageSize.Medium,
            true,
            false,
            true,
            ELuggageSize.Medium,
            null,
            null,
            null).Should().BeTrue();

        SavedAlertService.MatchesPreferences(
            EAlertAdType.Offer,
            null,
            false,
            false,
            false,
            ELuggageSize.None,
            null,
            null,
            null).Should().BeFalse();
    }
}
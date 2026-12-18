using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using RideShare.Application.Common;
using RideShare.Application.DTOs.Ad;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Device;
using RideShare.Application.DTOs.Notification;
using RideShare.Application.DTOs.Transport;
using RideShare.Application.Interfaces;
using RideShare.Application.Services;
using RideShare.Application.Validators;
using RideShare.Domain.Entities;
using RideShare.Domain.Enums;
using RideShare.Infrastructure.Repositories;
using Xunit;

namespace RideShare.UnitTests;

public class LocalizationAndDateRangeTests
{
    [Theory]
    [InlineData("2027-05-12", true, "2027-05-12T00:00:00Z")]
    [InlineData("2027-05-12T00:00:00Z", false, "2027-05-12T00:00:00Z")]
    [InlineData("2027-05-12T00:00:00+02:00", false, "2027-05-11T22:00:00Z")]
    [InlineData("2027-05-12T00:00:00+03:00", false, "2027-05-11T21:00:00Z")]
    [InlineData("2027-05-12T15:30:00+02:00", false, "2027-05-12T13:30:00Z")]
    public void ApiDateInput_TryParse_AcceptsDateOnlyAndOffsetTimestamps(
        string raw,
        bool expectedDateOnly,
        string expectedUtcIso)
    {
        var ok = ApiDateInput.TryParse(raw, out var parsed, out var error);

        ok.Should().BeTrue();
        error.Should().BeNull();
        parsed.IsDateOnly.Should().Be(expectedDateOnly);
        parsed.IsUnspecified.Should().BeFalse();
        parsed.UtcDateTime.Should().Be(DateTime.Parse(expectedUtcIso, null, System.Globalization.DateTimeStyles.AdjustToUniversal));
    }

    [Theory]
    [InlineData("2027-05-12T00:00:00")]
    [InlineData("2027-05-12T15:30:00")]
    [InlineData("not-a-date")]
    [InlineData("")]
    public void ApiDateInput_TryParse_RejectsOffsetLessTimestampsAndInvalidStrings(string raw)
    {
        var ok = ApiDateInput.TryParse(raw, out _, out var error);

        ok.Should().BeFalse();
        error.Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public void ApiDateInput_TypeConverter_SupportsScalarStringConversionAndRejectsUnspecified()
    {
        var converter = System.ComponentModel.TypeDescriptor.GetConverter(typeof(ApiDateInput));

        converter.CanConvertFrom(typeof(string)).Should().BeTrue();
        converter.CanConvertTo(typeof(string)).Should().BeTrue();

        var dateOnly = (ApiDateInput)converter.ConvertFromInvariantString("2027-05-12")!;
        dateOnly.IsDateOnly.Should().BeTrue();
        converter.ConvertToInvariantString(dateOnly).Should().Be("2027-05-12");

        var offset = (ApiDateInput)converter.ConvertFromInvariantString("2027-05-12T00:00:00+02:00")!;
        offset.IsDateOnly.Should().BeFalse();
        offset.UtcDateTime.Should().Be(new DateTime(2027, 5, 11, 22, 0, 0, DateTimeKind.Utc));

        var act = () => converter.ConvertFromInvariantString("2027-05-12T00:00:00");
        act.Should().Throw<FormatException>();
    }

    [Fact]
    public void AdFilterParams_ToUtc_ThrowsOnUnspecifiedKind()
    {
        var unspecified = new DateTime(2027, 5, 12, 10, 0, 0, DateTimeKind.Unspecified);

        var act = () => AdFilterParams.ToUtc(unspecified);

        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void TransportAdQueryHelper_GetToDateBound_HandlesDateOnlyUtcMidnightLocalOffsetMidnightAndExactTimestamps()
    {
        // 1. Explicit date-only -> whole UTC day [2027-05-12T00:00Z, 2027-05-13T00:00Z)
        var dateOnlyBound = TransportAdQueryHelper.GetToDateBound(
            new DateTimeOffset(2027, 5, 12, 0, 0, 0, TimeSpan.Zero),
            isDateOnly: true);
        dateOnlyBound.EndBoundary.Should().Be(new DateTime(2027, 5, 13, 0, 0, 0, DateTimeKind.Utc));
        dateOnlyBound.IsExclusive.Should().BeTrue();

        // 2. Explicit UTC+0 midnight (Z or +00:00) -> whole UTC day [2027-05-12T00:00Z, 2027-05-13T00:00Z)
        ApiDateInput.TryParse("2027-05-12T00:00:00Z", out var utcZ, out _).Should().BeTrue();
        ApiDateInput.TryParse("2027-05-12T00:00:00+00:00", out var utcPlusZero, out _).Should().BeTrue();

        var utcZBound = TransportAdQueryHelper.GetToDateBound(utcZ);
        utcZBound.EndBoundary.Should().Be(new DateTime(2027, 5, 13, 0, 0, 0, DateTimeKind.Utc));
        utcZBound.IsExclusive.Should().BeTrue();

        var utcPlusZeroBound = TransportAdQueryHelper.GetToDateBound(utcPlusZero);
        utcPlusZeroBound.EndBoundary.Should().Be(new DateTime(2027, 5, 13, 0, 0, 0, DateTimeKind.Utc));
        utcPlusZeroBound.IsExclusive.Should().BeTrue();

        // 3. Local-offset midnight (+02:00) -> whole local day < 2027-05-13T00:00+02:00 (2027-05-12T22:00Z)
        var plus2Bound = TransportAdQueryHelper.GetToDateBound(
            new DateTimeOffset(2027, 5, 12, 0, 0, 0, TimeSpan.FromHours(2)),
            isDateOnly: false);
        plus2Bound.EndBoundary.Should().Be(new DateTime(2027, 5, 12, 22, 0, 0, DateTimeKind.Utc));
        plus2Bound.IsExclusive.Should().BeTrue();

        // 4. Local-offset midnight (+03:00) -> whole local day < 2027-05-13T00:00+03:00 (2027-05-12T21:00Z)
        var plus3Bound = TransportAdQueryHelper.GetToDateBound(
            new DateTimeOffset(2027, 5, 12, 0, 0, 0, TimeSpan.FromHours(3)),
            isDateOnly: false);
        plus3Bound.EndBoundary.Should().Be(new DateTime(2027, 5, 12, 21, 0, 0, DateTimeKind.Utc));
        plus3Bound.IsExclusive.Should().BeTrue();

        // 5. Exact non-midnight timestamps -> exact UTC instant <= timestamp
        var exactOffsetBound = TransportAdQueryHelper.GetToDateBound(
            new DateTimeOffset(2027, 5, 12, 15, 30, 0, TimeSpan.FromHours(2)),
            isDateOnly: false);
        exactOffsetBound.EndBoundary.Should().Be(new DateTime(2027, 5, 12, 13, 30, 0, DateTimeKind.Utc));
        exactOffsetBound.IsExclusive.Should().BeFalse();

        var exactUtcBound = TransportAdQueryHelper.GetToDateBound(
            new DateTimeOffset(2027, 5, 12, 15, 30, 0, TimeSpan.Zero),
            isDateOnly: false);
        exactUtcBound.EndBoundary.Should().Be(new DateTime(2027, 5, 12, 15, 30, 0, DateTimeKind.Utc));
        exactUtcBound.IsExclusive.Should().BeFalse();

        // 6. Resolved exact UTC midnight (e.g. persisted alert from 02:00+02:00 or internal exact window) stays exact
        var resolvedExactMidnight = ApiDateInput.FromExactUtc(new DateTime(2027, 5, 12, 0, 0, 0, DateTimeKind.Utc));
        var resolvedExactBound = TransportAdQueryHelper.GetToDateBound(resolvedExactMidnight);
        resolvedExactBound.EndBoundary.Should().Be(new DateTime(2027, 5, 12, 0, 0, 0, DateTimeKind.Utc));
        resolvedExactBound.IsExclusive.Should().BeFalse();
    }

    [Theory]
    [InlineData("2026-12-20", true)]
    [InlineData("2026-12-20T00:00:00Z", true)]
    [InlineData("2026-12-20T00:00:00+00:00", true)]
    [InlineData("2026-12-20T00:00:00+02:00", true)]
    [InlineData("2026-12-20T00:00:00-05:00", true)]
    [InlineData("2026-12-20T00:00:01Z", false)]
    [InlineData("2026-12-20T02:00:00+02:00", false)]
    [InlineData("2026-12-20T15:30:00+00:00", false)]
    public void ApiDateInput_IsWholeDayToDate_TreatsMidnightUniformlyAcrossAllUtcOffsets(string raw, bool expectedWholeDay)
    {
        ApiDateInput.TryParse(raw, out var parsed, out var error).Should().BeTrue();
        error.Should().BeNull();

        ApiDateInput.IsWholeDayToDate(parsed.Value, parsed.IsDateOnly).Should().Be(expectedWholeDay);
        parsed.IsWholeDay.Should().Be(expectedWholeDay);
    }

    [Theory]
    [InlineData("2026-12-20", "2026-12-20", true)]
    [InlineData("2026-12-20T00:00:00Z", "2026-12-20T00:00:00Z", true)]
    [InlineData("2026-12-20T08:00:00Z", "2026-12-20T00:00:00Z", true)]
    [InlineData("2026-12-20T23:59:59Z", "2026-12-20T00:00:00Z", true)]
    [InlineData("2026-12-21T00:00:00Z", "2026-12-20T00:00:00Z", false)]
    [InlineData("2026-12-20T00:00:00+00:00", "2026-12-20T00:00:00+00:00", true)]
    [InlineData("2026-12-20T08:00:00+00:00", "2026-12-20T00:00:00+00:00", true)]
    [InlineData("2026-12-21T00:00:00+00:00", "2026-12-20T00:00:00+00:00", false)]
    [InlineData("2026-12-20T00:00:00+02:00", "2026-12-20T00:00:00+02:00", true)]
    [InlineData("2026-12-20T08:00:00+02:00", "2026-12-20T00:00:00+02:00", true)]
    [InlineData("2026-12-21T00:00:00+02:00", "2026-12-20T00:00:00+02:00", false)]
    [InlineData("2026-12-20T15:00:00Z", "2026-12-20T12:00:00Z", false)]
    [InlineData("2026-12-20T12:00:00Z", "2026-12-20T12:00:00Z", true)]
    public void AdFilterParamsValidator_IsValidDateRange_HandlesSameDayRangesUniformlyAcrossOffsets(
        string fromRaw,
        string toRaw,
        bool expectedValid)
    {
        ApiDateInput.TryParse(fromRaw, out var fromDate, out _).Should().BeTrue();
        ApiDateInput.TryParse(toRaw, out var toDate, out _).Should().BeTrue();

        AdFilterParamsValidator.IsValidDateRange(fromDate, toDate).Should().Be(expectedValid);

        var validator = new AdFilterParamsValidator();
        var result = validator.Validate(new AdFilterParams
        {
            FromDate = fromDate,
            ToDate = toDate
        });
        result.IsValid.Should().Be(expectedValid);
    }

    [Fact]
    public void SavedAlertService_BuildDateWindow_HandlesUtcZeroUtcTwoDateOnlyAndExactTimestampsUniformly()
    {
        ApiDateInput.TryParse("2026-12-20T08:00:00Z", out var fromUtcZ, out _).Should().BeTrue();
        ApiDateInput.TryParse("2026-12-20T00:00:00Z", out var toUtcZ, out _).Should().BeTrue();
        var utcZWindow = SavedAlertService.BuildDateWindow(new RideShare.Application.DTOs.Alert.CreateSavedAlertRequest
        {
            AdType = "Offer",
            OriginCity = "London",
            FromDate = fromUtcZ,
            ToDate = toUtcZ
        });
        utcZWindow.IsToDateWholeDay.Should().BeTrue();
        utcZWindow.FromDate.Should().Be(new DateTime(2026, 12, 20, 8, 0, 0, DateTimeKind.Utc));
        utcZWindow.ToDate.Should().Be(new DateTime(2026, 12, 20, 0, 0, 0, DateTimeKind.Utc));

        ApiDateInput.TryParse("2026-12-20T08:00:00+00:00", out var fromPlusZero, out _).Should().BeTrue();
        ApiDateInput.TryParse("2026-12-20T00:00:00+00:00", out var toPlusZero, out _).Should().BeTrue();
        var plusZeroWindow = SavedAlertService.BuildDateWindow(new RideShare.Application.DTOs.Alert.CreateSavedAlertRequest
        {
            AdType = "Offer",
            OriginCity = "London",
            FromDate = fromPlusZero,
            ToDate = toPlusZero
        });
        plusZeroWindow.IsToDateWholeDay.Should().BeTrue();

        ApiDateInput.TryParse("2026-12-20T08:00:00+02:00", out var fromPlus2, out _).Should().BeTrue();
        ApiDateInput.TryParse("2026-12-20T00:00:00+02:00", out var toPlus2, out _).Should().BeTrue();
        var plus2Window = SavedAlertService.BuildDateWindow(new RideShare.Application.DTOs.Alert.CreateSavedAlertRequest
        {
            AdType = "Offer",
            OriginCity = "Tallinn",
            FromDate = fromPlus2,
            ToDate = toPlus2
        });
        plus2Window.IsToDateWholeDay.Should().BeTrue();
        plus2Window.ToDate.Should().Be(new DateTime(2026, 12, 19, 22, 0, 0, DateTimeKind.Utc));

        ApiDateInput.TryParse("2026-12-20", out var dateOnly, out _).Should().BeTrue();
        var dateOnlyWindow = SavedAlertService.BuildDateWindow(new RideShare.Application.DTOs.Alert.CreateSavedAlertRequest
        {
            AdType = "Offer",
            OriginCity = "Tallinn",
            FromDate = dateOnly,
            ToDate = dateOnly
        });
        dateOnlyWindow.IsToDateWholeDay.Should().BeTrue();

        // Non-midnight local timestamp whose UTC equivalent is 00:00:00Z must remain exact (IsToDateWholeDay = false)
        ApiDateInput.TryParse("2026-12-20T02:00:00+02:00", out var exactOffsetMidnightUtc, out _).Should().BeTrue();
        var exactWindow = SavedAlertService.BuildDateWindow(new RideShare.Application.DTOs.Alert.CreateSavedAlertRequest
        {
            AdType = "Offer",
            OriginCity = "Tallinn",
            ToDate = exactOffsetMidnightUtc
        });
        exactWindow.IsToDateWholeDay.Should().BeFalse();
        exactWindow.ToDate.Should().Be(new DateTime(2026, 12, 20, 0, 0, 0, DateTimeKind.Utc));
    }

    [Fact]
    public void SavedAlertService_MatchesDateRange_AlignsWithGetToDateBoundAcrossAllBoundTypes()
    {
        // UTC+0 midnight (Z / +00:00): covers whole UTC day [2027-05-12T00:00Z, 2027-05-13T00:00Z)
        var utcMidnight = new DateTimeOffset(2027, 5, 12, 0, 0, 0, TimeSpan.Zero);
        SavedAlertService.MatchesDateRange(new DateTime(2027, 5, 12, 0, 0, 0, DateTimeKind.Utc), null, utcMidnight, isToDateOnly: false)
            .Should().BeTrue();
        SavedAlertService.MatchesDateRange(new DateTime(2027, 5, 12, 23, 59, 59, DateTimeKind.Utc), null, utcMidnight, isToDateOnly: false)
            .Should().BeTrue();
        SavedAlertService.MatchesDateRange(new DateTime(2027, 5, 13, 0, 0, 0, DateTimeKind.Utc), null, utcMidnight, isToDateOnly: false)
            .Should().BeFalse();

        // Persisted exact-instant UTC midnight (e.g. from 02:00+02:00) with isToDateWholeDay: false stays exact
        SavedAlertService.MatchesDateRange(
            new DateTime(2027, 5, 12, 0, 0, 0, DateTimeKind.Utc),
            null,
            new DateTime(2027, 5, 12, 0, 0, 0, DateTimeKind.Utc),
            isToDateWholeDay: false).Should().BeTrue();
        SavedAlertService.MatchesDateRange(
            new DateTime(2027, 5, 12, 0, 0, 1, DateTimeKind.Utc),
            null,
            new DateTime(2027, 5, 12, 0, 0, 0, DateTimeKind.Utc),
            isToDateWholeDay: false).Should().BeFalse();

        // Local-offset midnight (+02:00): covers [2027-05-11T22:00Z, 2027-05-12T22:00Z)
        var plus2From = new DateTimeOffset(2027, 5, 12, 0, 0, 0, TimeSpan.FromHours(2));
        var plus2To = new DateTimeOffset(2027, 5, 12, 0, 0, 0, TimeSpan.FromHours(2));
        SavedAlertService.MatchesDateRange(new DateTime(2027, 5, 11, 21, 59, 59, DateTimeKind.Utc), plus2From, plus2To)
            .Should().BeFalse();
        SavedAlertService.MatchesDateRange(new DateTime(2027, 5, 11, 22, 0, 0, DateTimeKind.Utc), plus2From, plus2To)
            .Should().BeTrue();
        SavedAlertService.MatchesDateRange(new DateTime(2027, 5, 12, 21, 59, 59, DateTimeKind.Utc), plus2From, plus2To)
            .Should().BeTrue();
        SavedAlertService.MatchesDateRange(new DateTime(2027, 5, 12, 22, 0, 0, DateTimeKind.Utc), plus2From, plus2To)
            .Should().BeFalse();

        // Local-offset midnight (+03:00): covers [2027-05-11T21:00Z, 2027-05-12T21:00Z)
        var plus3From = new DateTimeOffset(2027, 5, 12, 0, 0, 0, TimeSpan.FromHours(3));
        var plus3To = new DateTimeOffset(2027, 5, 12, 0, 0, 0, TimeSpan.FromHours(3));
        SavedAlertService.MatchesDateRange(new DateTime(2027, 5, 11, 21, 0, 0, DateTimeKind.Utc), plus3From, plus3To)
            .Should().BeTrue();
        SavedAlertService.MatchesDateRange(new DateTime(2027, 5, 12, 20, 59, 59, DateTimeKind.Utc), plus3From, plus3To)
            .Should().BeTrue();
        SavedAlertService.MatchesDateRange(new DateTime(2027, 5, 12, 21, 0, 0, DateTimeKind.Utc), plus3From, plus3To)
            .Should().BeFalse();

        // Exact timestamp (+02:00 non-midnight)
        var exactTo = new DateTimeOffset(2027, 5, 12, 15, 30, 0, TimeSpan.FromHours(2)); // 13:30Z
        SavedAlertService.MatchesDateRange(new DateTime(2027, 5, 12, 13, 30, 0, DateTimeKind.Utc), null, exactTo)
            .Should().BeTrue();
        SavedAlertService.MatchesDateRange(new DateTime(2027, 5, 12, 13, 30, 1, DateTimeKind.Utc), null, exactTo)
            .Should().BeFalse();
    }

    [Fact]
    public void TransportValidators_RejectUnspecifiedAndDefaultStartAtAndRecurrenceDates()
    {
        var needValidator = new CreateUpdateTransportNeedModelValidator();
        var offerValidator = new CreateUpdateTransportOfferModelValidator();

        var needWithUnspecified = new RideShare.Application.DTOs.TransportNeed.CreateUpdateTransportNeedModel
        {
            StartLocationId = Guid.NewGuid(),
            DestinationLocationId = Guid.NewGuid(),
            PersonCount = 1,
            Price = 10m,
            IsAd = true,
            StartAt = new DateTime(2027, 5, 12, 10, 0, 0, DateTimeKind.Unspecified)
        };
        needValidator.Validate(needWithUnspecified).IsValid.Should().BeFalse();

        needWithUnspecified.StartAt = DateTime.UtcNow.AddDays(1);
        needWithUnspecified.RecurrenceDates = [new DateTime(2027, 5, 13, 10, 0, 0, DateTimeKind.Unspecified)];
        needValidator.Validate(needWithUnspecified).IsValid.Should().BeFalse();

        var offerWithUnspecified = new RideShare.Application.DTOs.TransportOffer.CreateUpdateTransportOfferModel
        {
            StartLocationId = Guid.NewGuid(),
            DestinationLocationId = Guid.NewGuid(),
            VehicleId = Guid.NewGuid(),
            AvailableSeatCount = 2,
            Price = 10m,
            IsAd = true,
            StartAt = new DateTime(2027, 5, 12, 10, 0, 0, DateTimeKind.Unspecified)
        };
        offerValidator.Validate(offerWithUnspecified).IsValid.Should().BeFalse();

        offerWithUnspecified.StartAt = DateTime.UtcNow.AddDays(1);
        offerWithUnspecified.RecurrenceDates = [default];
        offerValidator.Validate(offerWithUnspecified).IsValid.Should().BeFalse();
    }

    [Theory]
    [InlineData("et", "et")]
    [InlineData("et-EE", "et")]
    [InlineData("et_EE", "et")]
    [InlineData("en", "en-GB")]
    [InlineData("en-GB", "en-GB")]
    [InlineData("en-US", "en-GB")]
    [InlineData("uk", "uk")]
    [InlineData("uk-UA", "uk")]
    [InlineData("uk_UA", "uk")]
    [InlineData("UK-ee", "uk")]
    [InlineData("ru", "ru")]
    [InlineData("ru-RU", "ru")]
    [InlineData("ru_EE", "ru")]
    [InlineData("RU", "ru")]
    public void SupportedLocales_NormalizeOrNull_AcceptsAllSupportedLocales(string raw, string expected)
    {
        SupportedLocales.NormalizeOrNull(raw).Should().Be(expected);
        SupportedLocales.IsValidOrEmpty(raw).Should().BeTrue();
    }

    [Theory]
    [InlineData("de")]
    [InlineData("fr-FR")]
    [InlineData("xx-INVALID")]
    [InlineData("ukr")]
    [InlineData("rus")]
    public void SupportedLocales_NormalizeOrNull_RejectsUnsupportedLocales(string raw)
    {
        SupportedLocales.NormalizeOrNull(raw).Should().BeNull();
        SupportedLocales.IsValidOrEmpty(raw).Should().BeFalse();
    }

    [Theory]
    [InlineData("et", "et-EE", "Europe/Tallinn")]
    [InlineData("uk", "uk-UA", "Europe/Tallinn")]
    [InlineData("uk-UA", "uk-UA", "Europe/Tallinn")]
    [InlineData("ru", "ru-RU", "Europe/Tallinn")]
    [InlineData("ru-RU", "ru-RU", "Europe/Tallinn")]
    [InlineData("en-GB", "en-GB", "UTC")]
    public void SupportedLocales_ResolvesCultureAndDisplayTimeZone(
        string locale,
        string expectedCulture,
        string expectedTimeZoneId)
    {
        SupportedLocales.GetCultureInfo(locale).Name.Should().Be(expectedCulture);
        var tz = SupportedLocales.GetDisplayTimeZone(locale);
        if (expectedTimeZoneId == "UTC")
        {
            tz.Should().Be(TimeZoneInfo.Utc);
        }
        else
        {
            tz.BaseUtcOffset.Should().Be(TimeSpan.FromHours(2));
        }
    }

    [Theory]
    [InlineData("uk")]
    [InlineData("uk-UA")]
    [InlineData("ru")]
    [InlineData("ru-RU")]
    public void LocaleValidators_AcceptUkrainianAndRussianLocales(string locale)
    {
        var registerValidator = new RegisterValidator();
        var regResult = registerValidator.Validate(new RideShare.Application.DTOs.Identity.Register
        {
            Email = "user@test.ee",
            FirstName = "Olena",
            LastName = "Kovalenko",
            Password = "Password1!",
            PasswordConfirmation = "Password1!",
            PreferredLocale = locale
        });
        regResult.IsValid.Should().BeTrue();

        var profileValidator = new UpdateProfileRequestValidator();
        var profileResult = profileValidator.Validate(new RideShare.Application.DTOs.Identity.UpdateProfileRequest
        {
            FirstName = "Olena",
            LastName = "Kovalenko",
            Email = "user@test.ee",
            PreferredLocale = locale
        });
        profileResult.IsValid.Should().BeTrue();

        var deviceValidator = new RegisterDeviceRequestValidator();
        var deviceResult = deviceValidator.Validate(new RegisterDeviceRequest
        {
            Platform = "iOS",
            PushToken = "token-123",
            Locale = locale
        });
        deviceResult.IsValid.Should().BeTrue();
    }

    [Fact]
    public void NotificationLocalizer_RendersAllKeysInAllFourSupportedLocales()
    {
        var sampleParams = new Dictionary<string, string>
        {
            ["originCity"] = "Tallinn",
            ["destinationCity"] = "Narva",
            ["startAtUtc"] = "2027-07-10T09:00:00.0000000Z",
            ["decisionCutoffAtUtc"] = "2027-07-10T08:00:00.0000000Z",
            ["price"] = "12.5",
            ["count"] = "2",
            ["remainingSeats"] = "2",
            ["pendingCount"] = "2",
            ["reason"] = "Plans changed",
            ["reasonKey"] = "listingDeletedByOwner",
            ["note"] = "Verified",
            ["untilUtc"] = "2027-07-20 12:00 UTC",
            ["senderName"] = "Olena",
            ["preview"] = "Привіт!",
            ["cutoffMinutes"] = "60",
            ["counterpartName"] = "Dmytro",
            ["changedFields"] = "departureTime,price",
            ["leadMinutes"] = "1440",
            ["actorRole"] = "Driver",
            ["actorName"] = "Dmytro",
            ["checkInStatus"] = "RunningLate",
            ["delayMinutes"] = "10"
        };

        foreach (var key in Enum.GetValues<NotificationContentKey>())
        {
            var template = new NotificationTemplate(key, sampleParams);
            var et = NotificationLocalizer.Render(template, SupportedLocales.Estonian);
            var en = NotificationLocalizer.Render(template, SupportedLocales.EnglishUk);
            var uk = NotificationLocalizer.Render(template, SupportedLocales.Ukrainian);
            var ru = NotificationLocalizer.Render(template, SupportedLocales.Russian);

            et.Title.Should().NotBeNullOrWhiteSpace($"key {key} et title");
            et.Body.Should().NotBeNullOrWhiteSpace($"key {key} et body");
            en.Title.Should().NotBeNullOrWhiteSpace($"key {key} en title");
            en.Body.Should().NotBeNullOrWhiteSpace($"key {key} en body");
            uk.Title.Should().NotBeNullOrWhiteSpace($"key {key} uk title");
            uk.Body.Should().NotBeNullOrWhiteSpace($"key {key} uk body");
            ru.Title.Should().NotBeNullOrWhiteSpace($"key {key} ru title");
            ru.Body.Should().NotBeNullOrWhiteSpace($"key {key} ru body");

            uk.Title.Should().NotBe(en.Title, $"key {key} uk title should be translated");
            ru.Title.Should().NotBe(en.Title, $"key {key} ru title should be translated");
            if (key != NotificationContentKey.ChatMessageReceived)
            {
                uk.Body.Should().NotBe(en.Body, $"key {key} uk body should be translated");
                ru.Body.Should().NotBe(en.Body, $"key {key} ru body should be translated");
            }
        }
    }

    [Fact]
    public void NotificationLocalizer_RendersLocalizedEstonianEnglishUkrainianAndRussianMessages()
    {
        var alertTemplate = new NotificationTemplate(
            NotificationContentKey.AlertMatchedOffer,
            new Dictionary<string, string>
            {
                ["originCity"] = "Tallinn",
                ["destinationCity"] = "Tartu",
                ["startAtUtc"] = "2027-07-10T09:00:00.0000000Z",
                ["price"] = "12.5",
                ["count"] = "2",
                ["adType"] = "Offer"
            });

        var etAlert = NotificationLocalizer.Render(alertTemplate, "et-EE");
        etAlert.Title.Should().Be("Uus sõidupakkumine: Tallinn → Tartu");
        etAlert.Body.Should().Contain("10.07.2027 12:00 (UTC+03:00)");
        etAlert.Body.Should().Contain("12,5 €");
        etAlert.Body.Should().NotContain("matched your saved alert");

        var enAlert = NotificationLocalizer.Render(alertTemplate, "en-GB");
        enAlert.Title.Should().Be("New ride offer: Tallinn → Tartu");
        enAlert.Body.Should().Contain("2027-07-10 09:00 (UTC)");
        enAlert.Body.Should().Contain("€12.5");

        var ukAlert = NotificationLocalizer.Render(alertTemplate, "uk-UA");
        ukAlert.Title.Should().Be("Нова пропозиція поїздки: Tallinn → Tartu");
        ukAlert.Body.Should().Contain("10.07.2027 12:00 (UTC+03:00)");
        ukAlert.Body.Should().Contain("12,5 €");
        ukAlert.Body.Should().Contain("2 місця");

        var ruAlert = NotificationLocalizer.Render(alertTemplate, "ru-RU");
        ruAlert.Title.Should().Be("Новое предложение поездки: Tallinn → Tartu");
        ruAlert.Body.Should().Contain("10.07.2027 12:00 (UTC+03:00)");
        ruAlert.Body.Should().Contain("12,5 €");
        ruAlert.Body.Should().Contain("2 места");
    }

    [Fact]
    public void NotificationLocalizer_RendersLateCancellationCooldownWarningInEstonianAndEnglish()
    {
        var template = new NotificationTemplate(
            NotificationContentKey.LateCancellationCooldownWarning,
            new Dictionary<string, string>
            {
                ["untilUtc"] = "2026-12-22 12:00 UTC"
            });

        var etText = NotificationLocalizer.Render(template, "et-EE");
        etText.TemplateKey.Should().Be("notification.lateCancellationCooldownWarning");
        etText.Title.Should().Be("Ajutine broneerimispiirang");
        etText.Body.Should().Contain("24 tundi enne väljumist");
        etText.Body.Should().Contain("2026-12-22 12:00 UTC");

        var enText = NotificationLocalizer.Render(template, "en-GB");
        enText.TemplateKey.Should().Be("notification.lateCancellationCooldownWarning");
        enText.Title.Should().Be("Temporary booking restriction");
        enText.Body.Should().Contain("within 24 hours of departure");
        enText.Body.Should().Contain("2026-12-22 12:00 UTC");
    }

    [Fact]
    public async Task NotificationService_NotifyTemplatedAsync_UsesUserPreferredLocaleAndDeviceLocale()
    {
        var userId = Guid.NewGuid();
        var uow = new LocaleStubUnitOfWork();
        uow.NotificationRepo.Recipients[userId] = new NotificationRecipientInfo(userId, "kati@test.ee", "Kati Kask", "et");
        uow.DeviceRepo.Targets.Add(new UserPushTarget(userId, "iOS", "ios-et-token", "et"));
        uow.DeviceRepo.Targets.Add(new UserPushTarget(userId, "Android", "android-en-token", "en-GB"));

        var emailSender = new RecordingEmailSender();
        var pushSender = new RecordingPushSender();
        var service = new NotificationService(
            uow,
            emailSender,
            NullLogger<NotificationService>.Instance,
            pushNotificationSender: pushSender);

        var template = new NotificationTemplate(
            NotificationContentKey.ChatMessageReceived,
            new Dictionary<string, string>
            {
                ["senderName"] = "Marten",
                ["preview"] = "Olen kohal!"
            });

        await service.NotifyTemplatedAsync(
            userId,
            ENotificationType.ChatMessageReceived,
            template,
            "/transportoffers/1",
            Guid.NewGuid());

        // In-app + email use user's PreferredLocale ("et")
        uow.NotificationRepo.Persisted.Should().ContainSingle(n =>
            n.Title == "Uus sõnum: Marten"
            && n.Body == "Olen kohal!"
            && n.TemplateKey == "notification.chatMessageReceived");
        emailSender.Sent.Should().ContainSingle(e => e.Subject == "[Tahan Küüti] Uus sõnum: Marten");

        // Push targets each use their own device locale
        pushSender.Sent.Should().ContainSingle(p => p.PushToken == "ios-et-token" && p.Title == "Uus sõnum: Marten");
        pushSender.Sent.Should().ContainSingle(p => p.PushToken == "android-en-token" && p.Title == "New message from Marten");
        pushSender.Sent.Should().OnlyContain(p => p.TemplateKey == "notification.chatMessageReceived" && p.TemplateParams != null);
    }

    private sealed class RecordingEmailSender : IEmailSender
    {
        public List<EmailMessage> Sent { get; } = [];
        public Task SendAsync(EmailMessage message, CancellationToken cancellationToken = default)
        {
            Sent.Add(message);
            return Task.CompletedTask;
        }
    }

    private sealed class RecordingPushSender : IPushNotificationSender
    {
        public List<PushNotificationMessage> Sent { get; } = [];
        public Task SendAsync(PushNotificationMessage message, CancellationToken cancellationToken = default)
        {
            Sent.Add(message);
            return Task.CompletedTask;
        }
    }

    private sealed class LocaleStubUnitOfWork : IUnitOfWork
    {
        public LocaleStubNotificationRepo NotificationRepo { get; } = new();
        public LocaleStubPreferenceRepo PreferenceRepo { get; } = new();
        public LocaleStubDeviceRepo DeviceRepo { get; } = new();

        public ILocationRepository Locations => throw new NotSupportedException();
        public IVehicleRepository Vehicles => throw new NotSupportedException();
        public ITransportNeedRepository TransportNeeds => throw new NotSupportedException();
        public ITransportOfferRepository TransportOffers => throw new NotSupportedException();
        public ITransportRepository Transports => throw new NotSupportedException();
        public IChatMessageRepository ChatMessages => throw new NotSupportedException();
        public INotificationRepository Notifications => NotificationRepo;
        public INotificationPreferenceRepository NotificationPreferences => PreferenceRepo;
        public IDepartureReminderLogRepository DepartureReminderLogs => throw new NotSupportedException();
        public ITripShareRepository TripShares => throw new NotSupportedException();
        public IUserDeviceRepository UserDevices => DeviceRepo;
        public IReviewRepository Reviews => throw new NotSupportedException();
        public IReportRepository Reports => throw new NotSupportedException();
        public IFaqRepository Faqs => throw new NotSupportedException();
        public ISavedAlertRepository SavedAlerts => throw new NotSupportedException();
        public IUserBlockRepository UserBlocks => throw new NotSupportedException();
        public IRefreshTokenRepository RefreshTokens => throw new NotSupportedException();
        public IUserRepository Users => throw new NotSupportedException();
        public Schedule AddSchedule(Schedule schedule) => throw new NotSupportedException();
        public void Detach(object entity) { }
        public void ClearChangeTracker() { }
        public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
        {
            NotificationRepo.Persisted.AddRange(NotificationRepo.Pending);
            NotificationRepo.Pending.Clear();
            return Task.FromResult(NotificationRepo.Persisted.Count);
        }
        public Task<T> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<T>> action, CancellationToken cancellationToken = default) =>
            action(cancellationToken);

        public Task<ServiceResult> ExecuteInTransactionAsync(Func<CancellationToken, Task<ServiceResult>> action, CancellationToken cancellationToken = default) =>
            action(cancellationToken);

        public Task<ServiceResult<T>> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<ServiceResult<T>>> action, CancellationToken cancellationToken = default) where T : notnull =>
            action(cancellationToken);
    }

    private sealed class LocaleStubNotificationRepo : INotificationRepository
    {
        public Dictionary<Guid, NotificationRecipientInfo> Recipients { get; } = [];
        public List<Notification> Pending { get; } = [];
        public List<Notification> Persisted { get; } = [];

        public Notification Add(Notification notification) { Pending.Add(notification); return notification; }
        public Task<NotificationRecipientInfo?> GetRecipientInfoAsync(Guid userId, CancellationToken cancellationToken = default) =>
            Task.FromResult(Recipients.GetValueOrDefault(userId));
        public Task<IReadOnlyDictionary<Guid, string?>> GetPreferredLocalesAsync(IReadOnlyCollection<Guid> userIds, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyDictionary<Guid, string?>>(userIds.ToDictionary(id => id, id => Recipients.GetValueOrDefault(id)?.PreferredLocale));
        public Task<PagedResult<NotificationModel>> GetForUserAsync(Guid userId, int page, int pageSize, bool unreadOnly = false, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<int> GetUnreadCountAsync(Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<Notification?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<int> MarkAllAsReadAsync(Guid userId, DateTime readAtUtc, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<HashSet<Guid>> GetNotifiedUserIdsForTransportAsync(Guid transportId, Guid passengerUserId, Guid driverUserId, ENotificationType type, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private sealed class LocaleStubPreferenceRepo : INotificationPreferenceRepository
    {
        public Task<NotificationChannelPreference> GetEffectivePreferenceAsync(Guid userId, ENotificationType type, CancellationToken cancellationToken = default) =>
            Task.FromResult(NotificationChannelPreference.Default);
        public Task<IReadOnlyDictionary<Guid, NotificationChannelPreference>> GetEffectivePreferencesAsync(IReadOnlyCollection<Guid> userIds, ENotificationType type, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyDictionary<Guid, NotificationChannelPreference>>(userIds.ToDictionary(id => id, _ => NotificationChannelPreference.Default));
        public Task<IReadOnlyList<UserNotificationPreference>> GetAllForUserReadOnlyAsync(Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<UserNotificationPreference>> GetAllForUserForUpdateAsync(Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public UserNotificationPreference Add(UserNotificationPreference preference) => throw new NotSupportedException();
        public Task<int> SoftDeleteByUserIdAsync(Guid userId, DateTime deletedAtUtc, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<string?> GetDepartureReminderMinutesRawAsync(Guid userId, CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);
        public Task UpdateDepartureReminderMinutesRawAsync(Guid userId, string serializedMinutes, DateTime modifiedAtUtc, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class LocaleStubDeviceRepo : IUserDeviceRepository
    {
        public List<UserPushTarget> Targets { get; } = [];
        public Task<IReadOnlyList<UserPushTarget>> GetPushTargetsForUserAsync(Guid userId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<UserPushTarget>>(Targets.Where(t => t.UserId == userId).ToList());
        public Task<IReadOnlyList<UserPushTarget>> GetPushTargetsForUsersAsync(IReadOnlyCollection<Guid> userIds, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<UserPushTarget>>(Targets.Where(t => userIds.Contains(t.UserId)).ToList());
        public Task<PagedResult<UserDeviceModel>> GetPagedForUserAsync(Guid userId, int page, int pageSize, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<UserDevice?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<UserDevice?> GetActiveByPushTokenAsync(string pushToken, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<UserDevice?> GetActiveByUserAndPushTokenAsync(Guid userId, string pushToken, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public UserDevice Add(UserDevice device) => throw new NotSupportedException();
        public void Detach(UserDevice device) => throw new NotSupportedException();
        public Task<int> SoftDeleteByUserIdAsync(Guid userId, DateTime deletedAtUtc, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<int> SoftDeleteBySessionFamilyAsync(Guid userId, Guid sessionFamilyId, DateTime deletedAtUtc, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<int> SoftDeleteOtherSessionFamiliesAsync(Guid userId, Guid currentSessionFamilyId, DateTime deletedAtUtc, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<int> SoftDeleteByPushTokenAsync(string pushToken, DateTime deletedAtUtc, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}
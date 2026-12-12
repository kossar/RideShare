using System.Globalization;
using System.Text;
using FluentAssertions;
using RideShare.Application.Common;
using RideShare.Application.DTOs.Notification;
using RideShare.Application.Validators;
using Xunit;

namespace RideShare.UnitTests;

public class DepartureReminderAndCalendarTests
{
    private static readonly DateTime FixedNow = new(2026, 12, 15, 10, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void DepartureReminderSchedule_ParsesDefaultCustomAndEmptyCorrectly()
    {
        DepartureReminderSchedule.Parse(null).Should().Equal([1440, 60]);
        DepartureReminderSchedule.Parse(string.Empty).Should().BeEmpty();
        DepartureReminderSchedule.Parse("30, 1440, 180, 60, 180")
            .Should().Equal([1440, 180, 60, 30]);
        DepartureReminderSchedule.Serialize([15, 180, 60, 180])
            .Should().Be("180,60,15");
        DepartureReminderSchedule.Serialize([])
            .Should().BeEmpty();
    }

    [Fact]
    public void DepartureReminderSchedule_GetDueLeadMinutes_SelectsAppropriateWindowsWithoutStaleFires()
    {
        IReadOnlyList<int> defaults = [1440, 60];

        // 25h out -> nothing due
        DepartureReminderSchedule.GetDueLeadMinutes(defaults, FixedNow.AddHours(25), FixedNow)
            .Should().BeEmpty();

        // 23h 50m out -> 24h reminder due
        DepartureReminderSchedule.GetDueLeadMinutes(defaults, FixedNow.AddHours(23).AddMinutes(50), FixedNow)
            .Should().Equal([1440]);

        // 2h out (e.g. ride accepted late) -> 24h skipped as stale, 1h not due yet
        DepartureReminderSchedule.GetDueLeadMinutes(defaults, FixedNow.AddHours(2), FixedNow)
            .Should().BeEmpty();

        // 45m out -> 1h reminder due
        DepartureReminderSchedule.GetDueLeadMinutes(defaults, FixedNow.AddMinutes(45), FixedNow)
            .Should().Equal([60]);

        // Custom schedule [2880, 180, 60, 15] at 12m out -> only 15m reminder fires
        IReadOnlyList<int> custom = [2880, 180, 60, 15];
        DepartureReminderSchedule.GetDueLeadMinutes(custom, FixedNow.AddMinutes(12), FixedNow)
            .Should().Equal([15]);

        // Custom schedule [2880, 180, 60, 15] at 2h 45m out -> 180m fires
        DepartureReminderSchedule.GetDueLeadMinutes(custom, FixedNow.AddMinutes(165), FixedNow)
            .Should().Equal([180]);
    }

    [Fact]
    public void UpdatePreferencesValidator_ValidatesDepartureReminderMinutes()
    {
        var validator = new UpdateNotificationPreferencesRequestValidator();

        var valid = validator.Validate(new UpdateNotificationPreferencesRequest
        {
            Preferences =
            [
                new NotificationPreferenceItemRequest
                {
                    Type = "DepartureReminder",
                    EmailEnabled = true,
                    PushEnabled = true,
                    InAppEnabled = true
                }
            ],
            DepartureReminderMinutes = [2880, 1440, 180, 60, 15]
        });
        valid.IsValid.Should().BeTrue();

        var duplicate = validator.Validate(new UpdateNotificationPreferencesRequest
        {
            Preferences =
            [
                new NotificationPreferenceItemRequest
                {
                    Type = "DepartureReminder",
                    EmailEnabled = true,
                    PushEnabled = true,
                    InAppEnabled = true
                }
            ],
            DepartureReminderMinutes = [60, 60]
        });
        duplicate.IsValid.Should().BeFalse();

        var outOfRange = validator.Validate(new UpdateNotificationPreferencesRequest
        {
            Preferences =
            [
                new NotificationPreferenceItemRequest
                {
                    Type = "DepartureReminder",
                    EmailEnabled = true,
                    PushEnabled = true,
                    InAppEnabled = true
                }
            ],
            DepartureReminderMinutes = [0, 20000]
        });
        outOfRange.IsValid.Should().BeFalse();
    }

    [Fact]
    public void NotificationLocalizer_RendersDepartureReminderInEnglishAndEstonian()
    {
        var startAt = new DateTime(2026, 12, 20, 12, 0, 0, DateTimeKind.Utc);
        var template = new NotificationTemplate(
            NotificationContentKey.DepartureReminder,
            new Dictionary<string, string>
            {
                ["originCity"] = "Tallinn",
                ["destinationCity"] = "Tartu",
                ["startAtUtc"] = startAt.ToString("O", CultureInfo.InvariantCulture),
                ["leadMinutes"] = "180",
                ["counterpartName"] = "Jaan Tamm"
            });

        var en = NotificationLocalizer.Render(template, "en-GB");
        en.Title.Should().Contain("3 hours").And.Contain("Tallinn → Tartu");
        en.Body.Should().Contain("3 hours").And.Contain("Jaan Tamm");

        var et = NotificationLocalizer.Render(template, "et-EE");
        et.Title.Should().Contain("3 tunni").And.Contain("Tallinn → Tartu");
        et.Body.Should().Contain("3 tunni pärast").And.Contain("Jaan Tamm");
    }

    [Fact]
    public void IcsCalendarBuilder_ProducesValidRfc5545ContentWithCrlfEscapingAndLineFolding()
    {
        var transportId = Guid.NewGuid();
        var duration = IcsCalendarBuilder.EstimateDurationMinutes(59.437, 24.7536, 58.378, 26.729);
        duration.Should().BeGreaterThan(60);

        IcsCalendarBuilder.EstimateDurationMinutes(null, null, null, null).Should().Be(60);

        var bytes = IcsCalendarBuilder.BuildRideCalendarBytes(new CalendarRideDetails(
            transportId,
            "Tallinn",
            "Viru 1; kesklinn, Harju",
            "Tartu",
            "Raekoja plats 1",
            FixedNow.AddDays(2),
            duration,
            "Passenger",
            "Jaan Tamm",
            "Skoda Octavia (123ABC)",
            "https://rideshare.ee/transportoffers/abc-123",
            FixedNow));

        var ics = Encoding.UTF8.GetString(bytes);
        ics.Should().Contain("\r\n");
        ics.Should().StartWith("BEGIN:VCALENDAR\r\n");
        ics.Should().Contain("VERSION:2.0\r\n");
        ics.Should().Contain("BEGIN:VEVENT\r\n");
        ics.Should().Contain($"UID:rideshare-transport-{transportId:D}@rideshare.ee\r\n");
        ics.Should().Contain("DTSTART:20261217T100000Z\r\n");
        ics.Should().Contain("STATUS:CONFIRMED\r\n");
        ics.Should().Contain("Viru 1\\; kesklinn\\, Harju");
        ics.Should().Contain("END:VEVENT\r\nEND:VCALENDAR\r\n");

        // Every unfolded physical line must stay <= 75 UTF-8 octets
        var physicalLines = ics.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        foreach (var line in physicalLines)
        {
            Encoding.UTF8.GetByteCount(line).Should().BeLessThanOrEqualTo(75);
        }
    }
}
using FluentAssertions;
using RideShare.Application.Helpers;
using Xunit;

namespace RideShare.UnitTests;

public class OccurrenceHelperTests
{
    [Fact]
    public void BuildOccurrences_WithNullRecurrenceDates_ReturnsSinglePrimaryUtcDate()
    {
        var primary = new DateTime(2027, 5, 10, 9, 30, 0, DateTimeKind.Utc);

        var result = OccurrenceHelper.BuildOccurrences(primary, null);

        result.Should().Equal(primary);
        result.Should().OnlyContain(d => d.Kind == DateTimeKind.Utc);
    }

    [Fact]
    public void BuildOccurrences_WithEmptyRecurrenceDates_ReturnsSinglePrimaryUtcDate()
    {
        var primary = new DateTime(2027, 5, 10, 9, 30, 0, DateTimeKind.Unspecified);

        var result = OccurrenceHelper.BuildOccurrences(primary, []);

        result.Should().HaveCount(1);
        result[0].Should().Be(new DateTime(2027, 5, 10, 9, 30, 0, DateTimeKind.Utc));
        result[0].Kind.Should().Be(DateTimeKind.Utc);
    }

    [Fact]
    public void BuildOccurrences_DeduplicatesPrimaryAndRecurrenceDatesAndSortsAscending()
    {
        var primary = new DateTime(2027, 5, 15, 10, 0, 0, DateTimeKind.Utc);
        var earlier = new DateTime(2027, 5, 12, 10, 0, 0, DateTimeKind.Utc);
        var later = new DateTime(2027, 5, 20, 10, 0, 0, DateTimeKind.Utc);
        var duplicatePrimary = new DateTime(2027, 5, 15, 10, 0, 0, DateTimeKind.Unspecified);
        var duplicateEarlier = new DateTime(2027, 5, 12, 10, 0, 0, DateTimeKind.Utc);

        var result = OccurrenceHelper.BuildOccurrences(
            primary,
            [later, duplicatePrimary, earlier, duplicateEarlier]);

        result.Should().Equal(earlier, primary, later);
        result.Should().OnlyContain(d => d.Kind == DateTimeKind.Utc);
    }

    [Fact]
    public void BuildOccurrences_ConvertsLocalDatesToUtcBeforeDeduplicatingAndSorting()
    {
        var primaryLocal = new DateTime(2027, 6, 1, 12, 0, 0, DateTimeKind.Local);
        var sameInstantUtc = primaryLocal.ToUniversalTime();
        var nextDayLocal = new DateTime(2027, 6, 2, 8, 0, 0, DateTimeKind.Local);

        var result = OccurrenceHelper.BuildOccurrences(primaryLocal, [sameInstantUtc, nextDayLocal]);

        result.Should().Equal(sameInstantUtc, nextDayLocal.ToUniversalTime());
        result.Should().OnlyContain(d => d.Kind == DateTimeKind.Utc);
    }
}
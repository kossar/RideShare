using FluentAssertions;
using RideShare.Application.DTOs.Common;
using Xunit;

namespace RideShare.UnitTests;

public class PaginationTests
{
    [Theory]
    [InlineData(0, 0, 1, 20)]
    [InlineData(-5, -10, 1, 20)]
    [InlineData(2, 50, 2, 50)]
    [InlineData(3, 500, 3, 100)]
    public void PaginationParams_Normalize_ClampsPageAndPageSize(
        int inputPage,
        int inputPageSize,
        int expectedPage,
        int expectedPageSize)
    {
        var (page, pageSize) = PaginationParams.Normalize(inputPage, inputPageSize);

        page.Should().Be(expectedPage);
        pageSize.Should().Be(expectedPageSize);
    }

    [Theory]
    [InlineData(-1, 10)]
    [InlineData(0, 10)]
    [InlineData(1, 1)]
    [InlineData(25, 25)]
    [InlineData(999, 50)]
    public void PaginationParams_ClampLatestCount_EnforcesBounds(int input, int expected)
    {
        PaginationParams.ClampLatestCount(input).Should().Be(expected);
    }

    [Fact]
    public void PagedResult_TotalPages_ComputesCeiling()
    {
        var result = new PagedResult<int>
        {
            Items = new[] { 1, 2 },
            Page = 1,
            PageSize = 2,
            TotalCount = 5
        };

        result.TotalPages.Should().Be(3);
    }
}
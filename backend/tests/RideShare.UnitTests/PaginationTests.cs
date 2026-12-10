using FluentAssertions;
using RideShare.Application.DTOs.Common;
using Xunit;

namespace RideShare.UnitTests;

public class PaginationTests
{
    [Theory]
    [InlineData(0, 0, 1, 20)]
    [InlineData(-5, -10, 1, 20)]
    [InlineData(int.MinValue, 0, 1, 20)]
    [InlineData(2, 50, 2, 50)]
    [InlineData(3, 500, 3, 100)]
    [InlineData(21474837, 100, 21474837, 100)]
    [InlineData(21474838, 100, 21474837, 100)]
    [InlineData(int.MaxValue, 100, 21474837, 100)]
    [InlineData(int.MaxValue, 500, 21474837, 100)]
    [InlineData(int.MaxValue, 20, 107374183, 20)]
    [InlineData(int.MaxValue, 0, 107374183, 20)]
    [InlineData(int.MaxValue, 1, int.MaxValue, 1)]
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
    [InlineData(int.MaxValue, 100)]
    [InlineData(21474838, 100)]
    [InlineData(int.MaxValue, 20)]
    [InlineData(int.MaxValue, 1)]
    [InlineData(int.MaxValue, 500)]
    [InlineData(int.MaxValue, 0)]
    [InlineData(int.MaxValue, -5)]
    [InlineData(int.MinValue, 100)]
    public void PaginationParams_CalculateSkip_NeverOverflowsOrBecomesNegative(int inputPage, int inputPageSize)
    {
        var (normalizedPage, normalizedPageSize) = PaginationParams.Normalize(inputPage, inputPageSize);
        var skip = PaginationParams.CalculateSkip(inputPage, inputPageSize);

        skip.Should().BeGreaterThanOrEqualTo(0);
        ((long)(normalizedPage - 1) * normalizedPageSize).Should().Be(skip);
    }

    [Fact]
    public void PaginationParams_GetMaxPage_PreventsIntOverflowForAllAllowedPageSizes()
    {
        for (var pageSize = 1; pageSize <= PaginationParams.MaxPageSize; pageSize++)
        {
            var maxPage = PaginationParams.GetMaxPage(pageSize);
            var offset = (long)(maxPage - 1) * pageSize;

            offset.Should().BeGreaterThanOrEqualTo(0);
            offset.Should().BeLessThanOrEqualTo(int.MaxValue);

            if (pageSize > 1)
            {
                ((long)maxPage * pageSize).Should().BeGreaterThan(int.MaxValue);
            }
        }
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
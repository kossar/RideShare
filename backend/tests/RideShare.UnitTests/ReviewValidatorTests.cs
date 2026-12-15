using FluentAssertions;
using RideShare.Application.DTOs.Review;
using RideShare.Application.Validators;
using Xunit;

namespace RideShare.UnitTests;

public class ReviewValidatorTests
{
    private readonly CreateReviewRequestValidator _validator = new();

    [Fact]
    public void CreateReview_RejectsEmptyTransportId()
    {
        var result = _validator.Validate(new CreateReviewRequest { TransportId = Guid.Empty, Rating = 5 });
        result.IsValid.Should().BeFalse();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(6)]
    public void CreateReview_RejectsOutOfRangeRating(int rating)
    {
        var result = _validator.Validate(new CreateReviewRequest { TransportId = Guid.NewGuid(), Rating = rating });
        result.IsValid.Should().BeFalse();
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(5)]
    public void CreateReview_AcceptsValidRatingAndOptionalComment(int rating)
    {
        var result = _validator.Validate(new CreateReviewRequest
        {
            TransportId = Guid.NewGuid(),
            Rating = rating,
            Comment = new string('a', CreateReviewRequestValidator.MaxCommentLength)
        });
        result.IsValid.Should().BeTrue();
    }

    [Fact]
    public void CreateReview_RejectsCommentOverMaxLength()
    {
        var result = _validator.Validate(new CreateReviewRequest
        {
            TransportId = Guid.NewGuid(),
            Rating = 5,
            Comment = new string('a', CreateReviewRequestValidator.MaxCommentLength + 1)
        });
        result.IsValid.Should().BeFalse();
    }
}

public class UserReviewsQueryParamsValidatorTests
{
    private readonly UserReviewsQueryParamsValidator _validator = new();

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("Driver")]
    [InlineData("Passenger")]
    [InlineData("driver")]
    [InlineData("PASSENGER")]
    public void Role_AcceptsNullBlankAndValidNamedRoles(string? role)
    {
        var result = _validator.Validate(new UserReviewsQueryParams { Role = role });
        result.IsValid.Should().BeTrue();
    }

    [Theory]
    [InlineData("Admin")]
    [InlineData("Rider")]
    [InlineData("0")]
    [InlineData("1")]
    public void Role_RejectsInvalidOrNumericValues(string role)
    {
        var result = _validator.Validate(new UserReviewsQueryParams { Role = role });
        result.IsValid.Should().BeFalse();
        result.Errors.Should().Contain(e => e.PropertyName == "role");
    }
}
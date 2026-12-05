using FluentAssertions;
using RideShare.Application.DTOs.Location;
using RideShare.Application.Validators;
using Xunit;

namespace RideShare.UnitTests;

public class LocationValidatorTests
{
    private readonly CreateUpdateLocationModelValidator _validator = new();

    private static CreateUpdateLocationModel ValidBase() => new()
    {
        Country = "Estonia",
        Province = "Harju",
        City = "Tallinn",
        Address = "Narva mnt 1"
    };

    [Fact]
    public void Validate_WithValidCoordinates_Succeeds()
    {
        var model = ValidBase();
        model.Latitude = 59.4370;
        model.Longitude = 24.7536;

        var result = _validator.Validate(model);

        result.IsValid.Should().BeTrue();
    }

    [Fact]
    public void Validate_WithOmittedCoordinates_Succeeds()
    {
        var model = ValidBase();

        var result = _validator.Validate(model);

        result.IsValid.Should().BeTrue();
    }

    [Theory]
    [InlineData(-90.1, 24.7)]
    [InlineData(90.1, 24.7)]
    [InlineData(59.4, -180.1)]
    [InlineData(59.4, 180.1)]
    [InlineData(double.NaN, 24.7)]
    [InlineData(59.4, double.PositiveInfinity)]
    public void Validate_WithOutOfRangeOrNonFiniteCoordinates_Fails(double lat, double lon)
    {
        var model = ValidBase();
        model.Latitude = lat;
        model.Longitude = lon;

        var result = _validator.Validate(model);

        result.IsValid.Should().BeFalse();
    }

    [Fact]
    public void Validate_WithOnlyOneCoordinateProvided_Fails()
    {
        var onlyLat = ValidBase();
        onlyLat.Latitude = 59.4370;

        var onlyLon = ValidBase();
        onlyLon.Longitude = 24.7536;

        _validator.Validate(onlyLat).IsValid.Should().BeFalse();
        _validator.Validate(onlyLon).IsValid.Should().BeFalse();
    }
}
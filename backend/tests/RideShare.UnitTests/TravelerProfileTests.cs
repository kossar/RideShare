using FluentAssertions;
using RideShare.Application.DTOs.Identity;
using RideShare.Application.Validators;
using RideShare.Domain.Enums;
using RideShare.Domain.Identity;
using Xunit;

namespace RideShare.UnitTests;

public class TravelerProfileTests
{
    [Fact]
    public void SanitizeBio_StripsHtmlTagsAndControlChars_AndNormalizesLineEndings()
    {
        TravelerProfileRules.SanitizeBio(null).Should().BeNull();
        TravelerProfileRules.SanitizeBio("   \t\r\n  ").Should().BeNull();
        TravelerProfileRules.SanitizeBio("<script>alert(1)</script>").Should().Be("alert(1)");
        TravelerProfileRules.SanitizeBio("  <b>Hello</b>\r\nI <3 coffee\u0007!  ")
            .Should().Be("Hello\nI <3 coffee!");
        TravelerProfileRules.SanitizeBio("<div>   </div>").Should().BeNull();
    }

    [Fact]
    public void SpokenLanguages_NormalizesLowercaseDeduplicates_AndRejectsInvalidCodes()
    {
        TravelerProfileRules.IsValidLanguageCode("et").Should().BeTrue();
        TravelerProfileRules.IsValidLanguageCode("EN").Should().BeTrue();
        TravelerProfileRules.IsValidLanguageCode("zz").Should().BeFalse();
        TravelerProfileRules.IsValidLanguageCode("eng").Should().BeFalse();
        TravelerProfileRules.IsValidLanguageCode("en-US").Should().BeFalse();
        TravelerProfileRules.IsValidLanguageCode("").Should().BeFalse();

        var ok = TravelerProfileRules.TryNormalizeSpokenLanguages(
            ["ET", "en", "et", " Fi "],
            out var normalized,
            out var error);
        ok.Should().BeTrue();
        error.Should().BeNull();
        normalized.Should().Equal("et", "en", "fi");

        var serialized = TravelerProfileRules.SerializeSpokenLanguages(["ET", "en", "et"]);
        serialized.Should().Be("et,en");
        TravelerProfileRules.ParseSpokenLanguages("ET, en, invalid, fi").Should().Equal("et", "en", "fi");
    }

    [Fact]
    public void User_UpdateTravelerProfile_EnforcesDomainInvariants_AndClearResetsFields()
    {
        var user = new User { Id = Guid.NewGuid(), FirstName = "Mari", LastName = "Tamm" };

        user.UpdateTravelerProfile("  <b>Calm</b> commuter  ", EChattiness.Moderate, EMusicPreference.DriversChoice, ["ET", "en"]);
        user.Bio.Should().Be("Calm commuter");
        user.Chattiness.Should().Be(EChattiness.Moderate);
        user.MusicPreference.Should().Be(EMusicPreference.DriversChoice);
        user.SpokenLanguages.Should().Be("et,en");

        var tooLong = new string('a', TravelerProfileRules.MaxBioLength + 1);
        Action actBio = () => user.UpdateTravelerProfile(tooLong, null, null, null);
        actBio.Should().Throw<ArgumentException>();

        Action actEnum = () => user.UpdateTravelerProfile(null, (EChattiness)99, null, null);
        actEnum.Should().Throw<ArgumentOutOfRangeException>();

        Action actLang = () => user.UpdateTravelerProfile(null, null, null, ["zz"]);
        actLang.Should().Throw<ArgumentException>();

        user.ClearTravelerProfile();
        user.Bio.Should().BeNull();
        user.Chattiness.Should().BeNull();
        user.MusicPreference.Should().BeNull();
        user.SpokenLanguages.Should().BeNull();
    }

    [Fact]
    public void UpdateProfileRequestValidator_ValidatesTravelerProfileFields()
    {
        var validator = new UpdateProfileRequestValidator();
        var valid = new UpdateProfileRequest
        {
            FirstName = "Mari",
            LastName = "Tamm",
            Email = "mari@rideshare.ee",
            Bio = new string('a', TravelerProfileRules.MaxBioLength),
            Chattiness = "moderate",
            MusicPreference = "OpenToRequests",
            SpokenLanguages = ["et", "EN", "fi"]
        };
        validator.Validate(valid).IsValid.Should().BeTrue();

        var overBio = new UpdateProfileRequest
        {
            FirstName = "Mari",
            LastName = "Tamm",
            Email = "mari@rideshare.ee",
            Bio = new string('a', TravelerProfileRules.MaxBioLength + 1)
        };
        validator.Validate(overBio).Errors.Should().Contain(e => e.PropertyName == nameof(UpdateProfileRequest.Bio));

        var badChattiness = new UpdateProfileRequest
        {
            FirstName = "Mari",
            LastName = "Tamm",
            Email = "mari@rideshare.ee",
            Chattiness = "1"
        };
        validator.Validate(badChattiness).Errors.Should().Contain(e => e.PropertyName == nameof(UpdateProfileRequest.Chattiness));

        var badMusic = new UpdateProfileRequest
        {
            FirstName = "Mari",
            LastName = "Tamm",
            Email = "mari@rideshare.ee",
            MusicPreference = "Jazz"
        };
        validator.Validate(badMusic).Errors.Should().Contain(e => e.PropertyName == nameof(UpdateProfileRequest.MusicPreference));

        var badLanguage = new UpdateProfileRequest
        {
            FirstName = "Mari",
            LastName = "Tamm",
            Email = "mari@rideshare.ee",
            SpokenLanguages = ["et", "xx"]
        };
        validator.Validate(badLanguage).IsValid.Should().BeFalse();

        var tooManyLanguages = new UpdateProfileRequest
        {
            FirstName = "Mari",
            LastName = "Tamm",
            Email = "mari@rideshare.ee",
            SpokenLanguages = ["et", "en", "ru", "fi", "lv", "lt", "de", "sv", "fr", "es", "it"]
        };
        validator.Validate(tooManyLanguages).Errors.Should().Contain(e => e.PropertyName == nameof(UpdateProfileRequest.SpokenLanguages));
    }
}
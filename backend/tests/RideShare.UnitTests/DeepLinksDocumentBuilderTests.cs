using FluentAssertions;
using RideShare.API.Configuration;
using Xunit;

namespace RideShare.UnitTests;

public class DeepLinksDocumentBuilderTests
{
    [Fact]
    public void BuildAppleAppSiteAssociation_PrefersAppleAppIdOverTeamAndBundle()
    {
        var options = new DeepLinksOptions
        {
            AppleAppId = "OVERRIDE12.ee.rideshare.override",
            AppleTeamId = "TEAM123456",
            IosBundleId = "ee.rideshare.ignored"
        };

        var doc = DeepLinksDocumentBuilder.BuildAppleAppSiteAssociation(options);

        doc.Should().NotBeNull();
        var detail = doc!.Applinks.Details.Should().ContainSingle().Subject;
        detail.AppId.Should().Be("OVERRIDE12.ee.rideshare.override");
        detail.AppIds.Should().Equal("OVERRIDE12.ee.rideshare.override");
        detail.Paths.Should().Equal(DeepLinksOptions.DefaultPaths);
    }

    [Fact]
    public void BuildAppleAppSiteAssociation_WithMultipleCommaSeparatedAppIds_OmitsSingularAppId()
    {
        var options = new DeepLinksOptions
        {
            AppleAppId = "TEAM1.ee.rideshare.prod, TEAM2.ee.rideshare.staging, TEAM1.ee.rideshare.prod"
        };

        var doc = DeepLinksDocumentBuilder.BuildAppleAppSiteAssociation(options);

        doc.Should().NotBeNull();
        var detail = doc!.Applinks.Details.Should().ContainSingle().Subject;
        detail.AppId.Should().BeNull();
        detail.AppIds.Should().Equal("TEAM1.ee.rideshare.prod", "TEAM2.ee.rideshare.staging");
    }

    [Fact]
    public void BuildAssetLinks_NormalizesDeduplicatesAndUppercasesFingerprints()
    {
        var options = new DeepLinksOptions
        {
            AndroidPackageName = " ee.rideshare.app ",
            AndroidSha256CertFingerprints = ["aa:bb:cc;dd:ee:ff", "AA:BB:CC", "   "]
        };

        var statements = DeepLinksDocumentBuilder.BuildAssetLinks(options);

        statements.Should().NotBeNull();
        var statement = statements!.Should().ContainSingle().Subject;
        statement.Relation.Should().Equal(DeepLinksDocumentBuilder.AndroidHandleAllUrlsRelation);
        statement.Target.Namespace.Should().Be(DeepLinksDocumentBuilder.AndroidTargetNamespace);
        statement.Target.PackageName.Should().Be("ee.rideshare.app");
        statement.Target.Sha256CertFingerprints.Should().Equal("AA:BB:CC", "DD:EE:FF");
    }

    [Fact]
    public void ResolvePaths_FiltersEmptyEntriesAndDeduplicates()
    {
        var options = new DeepLinksOptions
        {
            Paths = [" /trip/* ", "/transportoffers/*,/trip/*", " "]
        };

        var resolved = DeepLinksDocumentBuilder.ResolvePaths(options);

        resolved.Should().Equal("/trip/*", "/transportoffers/*");
    }
}
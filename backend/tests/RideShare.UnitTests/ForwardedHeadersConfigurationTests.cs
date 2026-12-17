using System.Net;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Configuration;
using RideShare.API.Configuration;
using Xunit;

namespace RideShare.UnitTests;

public class ForwardedHeadersConfigurationTests
{
    [Fact]
    public void Parse_ValidProxiesAndCidrNetworks_ParsesTrimsAndDeduplicates()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ForwardedHeaders:KnownProxies:0"] = " 172.28.0.2 ",
                ["ForwardedHeaders:KnownProxies:1"] = "",
                ["ForwardedHeaders:KnownProxies:2"] = "172.28.0.2",
                ["ForwardedHeaders:KnownProxies:3"] = "fd00::1",
                ["ForwardedHeaders:KnownNetworks:0"] = " 172.28.0.0/24 ",
                ["ForwardedHeaders:KnownNetworks:1"] = "   ",
                ["ForwardedHeaders:KnownNetworks:2"] = "fd00::/8",
                ["ForwardedHeaders:KnownIPNetworks:0"] = "172.28.0.0/24",
                ["ForwardedHeaders:KnownIPNetworks:1"] = "10.0.0.0/8"
            })
            .Build();

        var parsed = ForwardedHeadersConfiguration.Parse(config);

        parsed.KnownProxies.Should().Equal(
            IPAddress.Parse("172.28.0.2"),
            IPAddress.Parse("fd00::1"));

        parsed.KnownNetworks.Should().Equal(
            System.Net.IPNetwork.Parse("172.28.0.0/24"),
            System.Net.IPNetwork.Parse("fd00::/8"),
            System.Net.IPNetwork.Parse("10.0.0.0/8"));
    }

    [Fact]
    public void Apply_SetsExpectedHeadersLimitAndPreservesDefaultLoopbackTrust()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ForwardedHeaders:KnownProxies:0"] = "172.28.0.2",
                ["ForwardedHeaders:KnownNetworks:0"] = "172.28.0.0/24"
            })
            .Build();

        var options = new ForwardedHeadersOptions();
        var defaultProxyCount = options.KnownProxies.Count;
        var defaultNetworkCount = options.KnownIPNetworks.Count;

        var parsed = ForwardedHeadersConfiguration.Parse(config);
        ForwardedHeadersConfiguration.Apply(options, parsed);

        options.ForwardedHeaders.Should().Be(ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto);
        options.ForwardLimit.Should().Be(2);
        options.KnownProxies.Count.Should().Be(defaultProxyCount + 1);
        options.KnownProxies.Should().Contain(IPAddress.Parse("172.28.0.2"));
        options.KnownIPNetworks.Count.Should().Be(defaultNetworkCount + 1);
        options.KnownIPNetworks.Should().Contain(System.Net.IPNetwork.Parse("172.28.0.0/24"));
    }

    [Theory]
    [InlineData("not-a-cidr")]
    [InlineData("172.28.0.0")]
    [InlineData("172.28.0.0/abc")]
    [InlineData("172.28.0.0/33")]
    [InlineData("172.28.0.0/-1")]
    public void Parse_InvalidKnownNetworksEntry_ThrowsInvalidOperationException(string invalidCidr)
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ForwardedHeaders:KnownNetworks:0"] = invalidCidr
            })
            .Build();

        var act = () => ForwardedHeadersConfiguration.Parse(config);

        act.Should().Throw<InvalidOperationException>()
            .WithMessage($"*{invalidCidr}*ForwardedHeaders:KnownNetworks*");
    }

    [Fact]
    public void Parse_InvalidKnownIpNetworksEntry_ThrowsInvalidOperationException()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ForwardedHeaders:KnownIPNetworks:0"] = "invalid-cidr"
            })
            .Build();

        var act = () => ForwardedHeadersConfiguration.Parse(config);

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*invalid-cidr*ForwardedHeaders:KnownIPNetworks*");
    }

    [Fact]
    public void Parse_InvalidKnownProxyEntry_ThrowsInvalidOperationException()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ForwardedHeaders:KnownProxies:0"] = "not-an-ip"
            })
            .Build();

        var act = () => ForwardedHeadersConfiguration.Parse(config);

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*not-an-ip*ForwardedHeaders:KnownProxies*");
    }
}
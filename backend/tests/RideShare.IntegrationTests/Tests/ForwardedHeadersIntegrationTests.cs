using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using RideShare.Application.DTOs.Identity;
using RideShare.IntegrationTests.Factories;
using Xunit;

namespace RideShare.IntegrationTests.Tests;

public class ForwardedHeadersIntegrationTests : IClassFixture<RideShareWebApplicationFactory>
{
    private const string RemoteIpOverrideHeader = "X-Test-Remote-Ip";
    private readonly RideShareWebApplicationFactory _factory;

    public ForwardedHeadersIntegrationTests(RideShareWebApplicationFactory factory)
    {
        _factory = factory;
    }

    private WebApplicationFactory<Program> CreateFactoryWithRemoteIpOverride(
        params (string Key, string Value)[] settings)
    {
        return _factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("test_database_name", Guid.NewGuid().ToString("N"));
            builder.UseSetting("test_seed_data", "false");

            foreach (var (key, value) in settings)
            {
                builder.UseSetting(key, value);
            }

            builder.ConfigureServices(services =>
            {
                services.AddSingleton<IStartupFilter, TestRemoteIpStartupFilter>();
            });
        });
    }

    [Fact]
    public async Task KnownNetworks_TrustedDockerCidr_PartitionsAuthRateLimitByClientIp()
    {
        await using var factory = CreateFactoryWithRemoteIpOverride(
            ("ForwardedHeaders:KnownNetworks:0", "172.28.0.0/24"),
            ("RateLimiting:Enabled", "true"),
            ("RateLimiting:AuthPermitLimit", "2"),
            ("RateLimiting:AuthWindowSeconds", "60"));

        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });

        var loginPayload = new Login
        {
            Email = "nobody@rideshare.ee",
            Password = "WrongPassword1!"
        };

        // Simulate caddy (172.28.0.2) -> web/nginx (172.28.0.3) -> api for Client A (203.0.113.10)
        for (var i = 0; i < 2; i++)
        {
            using var req = CreateProxiedLoginRequest(loginPayload, remoteIp: "172.28.0.3", forwardedFor: "203.0.113.10, 172.28.0.2");
            var resp = await client.SendAsync(req);
            resp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        }

        // 3rd request from Client A through the same proxy chain hits Client A's rate-limit bucket
        using (var limitedReq = CreateProxiedLoginRequest(loginPayload, remoteIp: "172.28.0.3", forwardedFor: "203.0.113.10, 172.28.0.2"))
        {
            var limitedResp = await client.SendAsync(limitedReq);
            limitedResp.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
        }

        // Client B (203.0.113.20) behind the exact same proxy containers retains an independent bucket
        using (var clientBReq = CreateProxiedLoginRequest(loginPayload, remoteIp: "172.28.0.3", forwardedFor: "203.0.113.20, 172.28.0.2"))
        {
            var clientBResp = await client.SendAsync(clientBReq);
            clientBResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        }
    }

    [Fact]
    public async Task KnownNetworks_UntrustedDirectClient_IgnoresSpoofedXForwardedForForRateLimiting()
    {
        await using var factory = CreateFactoryWithRemoteIpOverride(
            ("ForwardedHeaders:KnownNetworks:0", "172.28.0.0/24"),
            ("RateLimiting:Enabled", "true"),
            ("RateLimiting:AuthPermitLimit", "2"),
            ("RateLimiting:AuthWindowSeconds", "60"));

        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });

        var loginPayload = new Login
        {
            Email = "nobody@rideshare.ee",
            Password = "WrongPassword1!"
        };

        // Untrusted client (198.51.100.10) rotates spoofed X-Forwarded-For values;
        // ForwardedHeadersMiddleware must ignore them so all requests share 198.51.100.10's bucket.
        using (var req1 = CreateProxiedLoginRequest(loginPayload, remoteIp: "198.51.100.10", forwardedFor: "203.0.113.1"))
        {
            (await client.SendAsync(req1)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        }

        using (var req2 = CreateProxiedLoginRequest(loginPayload, remoteIp: "198.51.100.10", forwardedFor: "203.0.113.2"))
        {
            (await client.SendAsync(req2)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        }

        using (var req3 = CreateProxiedLoginRequest(loginPayload, remoteIp: "198.51.100.10", forwardedFor: "203.0.113.3"))
        {
            (await client.SendAsync(req3)).StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
        }
    }

    [Fact]
    public async Task KnownNetworks_TrustedProxyRespectsXForwardedProtoHttps_UntrustedIsIgnored()
    {
        await using var factory = CreateFactoryWithRemoteIpOverride(
            ("ForwardedHeaders:KnownNetworks:0", "172.28.0.0/24"),
            ("DISABLE_HTTPS_REDIRECTION", "false"),
            ("HTTPS_PORT", "443"));

        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            BaseAddress = new Uri("http://localhost")
        });

        // Trusted CIDR proxy sending X-Forwarded-Proto: https -> scheme becomes https, no HTTPS redirect
        using (var trustedReq = new HttpRequestMessage(HttpMethod.Get, "/health"))
        {
            trustedReq.Headers.TryAddWithoutValidation(RemoteIpOverrideHeader, "172.28.0.3");
            trustedReq.Headers.TryAddWithoutValidation("X-Forwarded-Proto", "https");
            var trustedResp = await client.SendAsync(trustedReq);
            trustedResp.StatusCode.Should().Be(HttpStatusCode.OK);
        }

        // Untrusted client spoofing X-Forwarded-Proto: https -> header ignored, scheme stays http, redirected to https
        using (var untrustedReq = new HttpRequestMessage(HttpMethod.Get, "/health"))
        {
            untrustedReq.Headers.TryAddWithoutValidation(RemoteIpOverrideHeader, "198.51.100.10");
            untrustedReq.Headers.TryAddWithoutValidation("X-Forwarded-Proto", "https");
            var untrustedResp = await client.SendAsync(untrustedReq);
            untrustedResp.StatusCode.Should().Be(HttpStatusCode.TemporaryRedirect);
            untrustedResp.Headers.Location.Should().Be(new Uri("https://localhost/health"));
        }
    }

    [Fact]
    public async Task KnownIpNetworks_AliasSection_TrustsConfiguredCidr()
    {
        await using var factory = CreateFactoryWithRemoteIpOverride(
            ("ForwardedHeaders:KnownIPNetworks:0", "172.29.0.0/24"),
            ("DISABLE_HTTPS_REDIRECTION", "false"),
            ("HTTPS_PORT", "443"));

        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            BaseAddress = new Uri("http://localhost")
        });

        using var req = new HttpRequestMessage(HttpMethod.Get, "/health");
        req.Headers.TryAddWithoutValidation(RemoteIpOverrideHeader, "172.29.0.5");
        req.Headers.TryAddWithoutValidation("X-Forwarded-Proto", "https");
        var resp = await client.SendAsync(req);

        resp.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Theory]
    [InlineData("not-a-cidr")]
    [InlineData("172.28.0.0")]
    [InlineData("172.28.0.0/33")]
    public void Startup_InvalidKnownNetworkCidr_ThrowsInvalidOperationException(string invalidCidr)
    {
        var act = () =>
        {
            using var factory = _factory.WithWebHostBuilder(builder =>
            {
                builder.UseSetting("ForwardedHeaders:KnownNetworks:0", invalidCidr);
            });
            _ = factory.CreateClient();
        };

        act.Should().Throw<InvalidOperationException>();
    }

    private static HttpRequestMessage CreateProxiedLoginRequest(
        Login payload,
        string remoteIp,
        string forwardedFor)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "api/v1/Account/Login")
        {
            Content = JsonContent.Create(payload)
        };
        request.Headers.TryAddWithoutValidation(RemoteIpOverrideHeader, remoteIp);
        request.Headers.TryAddWithoutValidation("X-Forwarded-For", forwardedFor);
        return request;
    }

    private sealed class TestRemoteIpStartupFilter : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next)
        {
            return app =>
            {
                app.Use(async (context, nextMiddleware) =>
                {
                    if (context.Request.Headers.TryGetValue(RemoteIpOverrideHeader, out var rawIp)
                        && IPAddress.TryParse(rawIp.ToString(), out var ip))
                    {
                        context.Connection.RemoteIpAddress = ip;
                    }

                    await nextMiddleware();
                });

                next(app);
            };
        }
    }
}
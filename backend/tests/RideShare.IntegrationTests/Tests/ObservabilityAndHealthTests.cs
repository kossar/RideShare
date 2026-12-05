using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using RideShare.API.Middleware;
using RideShare.IntegrationTests.Factories;
using Serilog.Core;
using Serilog.Events;
using Serilog.Formatting.Compact;
using Xunit;

namespace RideShare.IntegrationTests.Tests;

public class ObservabilityAndHealthTests : IClassFixture<RideShareWebApplicationFactory>
{
    private readonly RideShareWebApplicationFactory _factory;

    public ObservabilityAndHealthTests(RideShareWebApplicationFactory factory)
    {
        _factory = factory;
    }

    private sealed class FailingReadinessCheck : IHealthCheck
    {
        public Task<HealthCheckResult> CheckHealthAsync(
            HealthCheckContext context,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(HealthCheckResult.Unhealthy("Database is unreachable."));
    }

    private sealed class InMemoryJsonSink : ILogEventSink
    {
        private readonly CompactJsonFormatter _formatter = new();
        public ConcurrentQueue<string> Lines { get; } = new();

        public void Emit(LogEvent logEvent)
        {
            using var writer = new StringWriter();
            _formatter.Format(logEvent, writer);
            Lines.Enqueue(writer.ToString().Trim());
        }
    }

    [Fact]
    public async Task HealthProbes_LiveAndReadyReturn200WhenHealthy()
    {
        using var client = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        (await client.GetAsync("/health")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await client.GetAsync("/health/live")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await client.GetAsync("/health/ready")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task HealthReady_Returns503WhenDatabaseIsUnreachable_WhileLiveRemains200()
    {
        using var degradedFactory = _factory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureTestServices(services =>
            {
                services.Configure<HealthCheckServiceOptions>(options =>
                {
                    options.Registrations.Clear();
                    options.Registrations.Add(new HealthCheckRegistration(
                        "database",
                        _ => new FailingReadinessCheck(),
                        failureStatus: HealthStatus.Unhealthy,
                        tags: ["ready"]));
                });
            });
        });

        using var client = degradedFactory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        (await client.GetAsync("/health/live")).StatusCode.Should().Be(HttpStatusCode.OK);
        var readyResp = await client.GetAsync("/health/ready");
        readyResp.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        var body = await readyResp.Content.ReadAsStringAsync();
        body.Should().Be("Unhealthy");
        body.Should().NotContain("Host=").And.NotContain("Password=");
    }

    [Fact]
    public async Task CorrelationIdMiddleware_EchoesSafeId_GeneratesWhenMissing_AndRejectsUnsafeOrOverlongHeaders()
    {
        using var client = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        // 1. Missing header -> generates valid correlation ID
        var generatedResp = await client.GetAsync("/health/live");
        generatedResp.StatusCode.Should().Be(HttpStatusCode.OK);
        generatedResp.Headers.TryGetValues(CorrelationIdMiddleware.HeaderName, out var generatedValues).Should().BeTrue();
        var generatedId = generatedValues!.Single();
        generatedId.Should().NotBeNullOrWhiteSpace();
        generatedId.Length.Should().Be(32);

        // 2. Safe incoming header -> echoed verbatim
        using var customReq = new HttpRequestMessage(HttpMethod.Get, "/health/live");
        customReq.Headers.Add(CorrelationIdMiddleware.HeaderName, "req-abc_123.test");
        var customResp = await client.SendAsync(customReq);
        customResp.Headers.GetValues(CorrelationIdMiddleware.HeaderName).Single().Should().Be("req-abc_123.test");

        // 3. Unsafe incoming header (spaces/special chars) -> replaced with fresh safe ID
        using var unsafeReq = new HttpRequestMessage(HttpMethod.Get, "/health/live");
        unsafeReq.Headers.Add(CorrelationIdMiddleware.HeaderName, "bad id with spaces!");
        var unsafeResp = await client.SendAsync(unsafeReq);
        var sanitizedId = unsafeResp.Headers.GetValues(CorrelationIdMiddleware.HeaderName).Single();
        sanitizedId.Should().NotBe("bad id with spaces!");
        sanitizedId.Length.Should().Be(32);

        // 4. Overlong header (> 64 chars) -> replaced with fresh safe ID
        var overlong = new string('a', 65);
        using var overlongReq = new HttpRequestMessage(HttpMethod.Get, "/health/live");
        overlongReq.Headers.Add(CorrelationIdMiddleware.HeaderName, overlong);
        var overlongResp = await client.SendAsync(overlongReq);
        var replacedId = overlongResp.Headers.GetValues(CorrelationIdMiddleware.HeaderName).Single();
        replacedId.Should().NotBe(overlong);
        replacedId.Length.Should().Be(32);
    }

    [Fact]
    public async Task RealHttpRequest_EmitsStructuredJsonLogWithCorrelationAndTraceIds_WithoutLeakingAuthorization()
    {
        var sink = new InMemoryJsonSink();
        using var factory = _factory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureTestServices(services =>
            {
                services.AddSingleton<ILogEventSink>(sink);
            });
        });

        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        const string secretToken = "super-secret-jwt-value-must-never-be-logged";
        const string correlationId = "corr-e2e-test-789";

        using var req = new HttpRequestMessage(HttpMethod.Get, "/api/v1/Faq");
        req.Headers.Add(CorrelationIdMiddleware.HeaderName, correlationId);
        req.Headers.Add("Authorization", $"Bearer {secretToken}");

        var resp = await client.SendAsync(req);
        resp.StatusCode.Should().Be(HttpStatusCode.OK);

        var matchingLogs = sink.Lines
            .Where(line => line.Contains(correlationId, StringComparison.Ordinal))
            .ToList();

        matchingLogs.Should().NotBeEmpty();
        foreach (var line in matchingLogs)
        {
            using var doc = JsonDocument.Parse(line);
            doc.RootElement.GetProperty("CorrelationId").GetString().Should().Be(correlationId);
            doc.RootElement.GetProperty("TraceId").GetString().Should().NotBeNullOrWhiteSpace();
            doc.RootElement.GetProperty("Service").GetString().Should().Be("RideShare.API");
            line.Should().NotContain(secretToken);
        }
    }
}
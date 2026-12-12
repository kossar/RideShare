using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using RideShare.Application.DTOs.Identity;
using RideShare.Application.DTOs.Location;
using RideShare.Application.DTOs.Transport;
using RideShare.Application.DTOs.TransportNeed;
using RideShare.Application.DTOs.Vehicle;
using RideShare.Application.Interfaces;
using RideShare.Infrastructure.Services;
using RideShare.IntegrationTests.Factories;
using RideShare.IntegrationTests.Helpers;
using Xunit;

namespace RideShare.IntegrationTests.Tests;

public class PerformanceOptimizationsTests : IClassFixture<RideShareWebApplicationFactory>
{
    private readonly RideShareWebApplicationFactory _factory;

    public PerformanceOptimizationsTests(RideShareWebApplicationFactory factory)
    {
        _factory = factory;
    }

    private sealed class RecordingEmailTransport : IEmailTransport
    {
        public ConcurrentQueue<EmailMessage> Delivered { get; } = new();
        private readonly TaskCompletionSource<EmailMessage> _firstMessage =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<EmailMessage> WaitForNotificationAsync(TimeSpan timeout) =>
            _firstMessage.Task.WaitAsync(timeout);

        public Task SendAsync(EmailMessage message, CancellationToken cancellationToken = default)
        {
            Delivered.Enqueue(message);
            if (message.Subject.Contains("New ride offer received", StringComparison.Ordinal))
            {
                _firstMessage.TrySetResult(message);
            }
            return Task.CompletedTask;
        }
    }

    [Fact]
    public async Task EmailQueue_DeliversNotificationAsynchronouslyViaBackgroundWorker()
    {
        var transport = new RecordingEmailTransport();
        using var factory = _factory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IEmailTransport>();
                services.AddSingleton<IEmailTransport>(transport);
            });
        });

        using var passenger = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var driver = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var passengerEmail = $"perf_pass_{Guid.NewGuid():N}@rideshare.ee";
        var pReg = await (await passenger.PostAsJsonAsync("api/v1/Account/Register", new Register
        {
            Email = passengerEmail,
            Password = "Password1!",
            PasswordConfirmation = "Password1!",
            FirstName = "Perf",
            LastName = "Passenger"
        })).Content.ReadFromJsonAsync<JwtResponse>();
        await factory.ConfirmUserEmailAsync(passengerEmail);
        passenger.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", pReg!.Token);

        var driverEmail = $"perf_drv_{Guid.NewGuid():N}@rideshare.ee";
        var dReg = await (await driver.PostAsJsonAsync("api/v1/Account/Register", new Register
        {
            Email = driverEmail,
            Password = "Password1!",
            PasswordConfirmation = "Password1!",
            FirstName = "Perf",
            LastName = "Driver"
        })).Content.ReadFromJsonAsync<JwtResponse>();
        await factory.ConfirmUserEmailAsync(driverEmail);
        driver.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", dReg!.Token);

        var need = await (await passenger.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Riia 2" },
            PersonCount = 1,
            Price = 10m,
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(2)
        })).Content.ReadFromJsonAsync<TransportNeedModel>();

        var offerResp = await driver.PostAsJsonAsync($"api/v1/Transports/offer-for-need/{need!.Id}", new OfferForNeedRequest
        {
            Vehicle = new CreateUpdateVehicleModel { Make = "VW", Model = "Golf", Number = "111PRF" },
            AvailableSeatCount = 2,
            Price = 10m
        });
        offerResp.StatusCode.Should().Be(HttpStatusCode.Created);

        var delivered = await transport.WaitForNotificationAsync(TimeSpan.FromSeconds(5));
        delivered.ToEmail.Should().Be(passengerEmail);
        delivered.Subject.Should().Contain("New ride offer received");
    }

    [Fact]
    public async Task ResponseCompression_CompressesJsonResponsesWhenAccepted()
    {
        using var client = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var request = new HttpRequestMessage(HttpMethod.Get, "api/v1/Faq");
        request.Headers.AcceptEncoding.Add(new StringWithQualityHeaderValue("gzip"));

        var response = await client.SendAsync(request);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        response.Content.Headers.ContentEncoding.Should().Contain("gzip");
    }
}
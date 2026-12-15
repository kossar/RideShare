using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging.Abstractions;
using RideShare.Application.DTOs.Ad;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Identity;
using RideShare.Application.DTOs.Location;
using RideShare.Application.DTOs.TransportNeed;
using RideShare.Application.Interfaces;
using RideShare.Infrastructure.Services;
using RideShare.IntegrationTests.Factories;
using RideShare.IntegrationTests.Helpers;
using Xunit;

namespace RideShare.IntegrationTests.Tests;

public class LocationGeocodingTests : IClassFixture<RideShareWebApplicationFactory>
{
    private readonly RideShareWebApplicationFactory _factory;

    public LocationGeocodingTests(RideShareWebApplicationFactory factory)
    {
        _factory = factory;
    }

    private HttpClient CreateClient() =>
        _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    private async Task<string> RegisterAsync(HttpClient client, string email)
    {
        var resp = await client.PostAsJsonAsync("api/v1/Account/Register", new Register
        {
            Email = email,
            Password = "Password123!",
            PasswordConfirmation = "Password123!",
            FirstName = "Geo",
            LastName = "Tester",
            PhoneNumber = "+3725551234"
        });
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        await _factory.ConfirmUserEmailAsync(email);
        var jwt = await resp.Content.ReadFromJsonAsync<JwtResponse>();
        return jwt!.Token;
    }

    [Fact]
    public async Task NominatimGeocodingService_ParsesResults_SkipsNaN_AndCachesRepeatQueries()
    {
        var calls = 0;
        const string payload = """
        [
          {
            "display_name": "Invalid NaN Place",
            "name": "Invalid",
            "lat": "NaN",
            "lon": "24.7574123"
          },
          {
            "display_name": "Narva mnt 1, Kesklinn, Tallinn, Harju maakond, Estonia",
            "name": "Narva mnt 1",
            "lat": "59.4372155",
            "lon": "24.7574123",
            "address": {
              "country": "Estonia",
              "county": "Harju maakond",
              "city": "Tallinn",
              "road": "Narva mnt",
              "house_number": "1"
            }
          }
        ]
        """;

        using var handler = new StubHttpMessageHandler(_ =>
        {
            calls++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(payload, Encoding.UTF8, "application/json")
            });
        });
        using var httpClient = new HttpClient(handler)
        {
            BaseAddress = new Uri(NominatimGeocodingService.DefaultBaseUrl)
        };
        using var cache = new NominatimGeocodingCache(TimeSpan.Zero);
        var service = new NominatimGeocodingService(
            httpClient,
            cache,
            NullLogger<NominatimGeocodingService>.Instance);

        var first = await service.SearchAsync("Narva mnt 1, Tallinn", 5);
        var second = await service.SearchAsync("  narva mnt 1, tallinn  ", 5);

        calls.Should().Be(1);
        first.Should().HaveCount(1);
        first[0].Country.Should().Be("Estonia");
        first[0].Province.Should().Be("Harju maakond");
        first[0].City.Should().Be("Tallinn");
        first[0].Address.Should().Be("Narva mnt 1");
        first[0].Latitude.Should().BeApproximately(59.4372155, 0.0001);
        first[0].Longitude.Should().BeApproximately(24.7574123, 0.0001);
        second.Should().BeEquivalentTo(first);
    }

    [Fact]
    public async Task NominatimGeocodingService_ReturnsEmptyFallback_OnTimeoutOrUpstreamError()
    {
        using var timeoutHandler = new StubHttpMessageHandler(_ =>
            throw new TaskCanceledException("Simulated upstream timeout"));
        using var timeoutClient = new HttpClient(timeoutHandler)
        {
            BaseAddress = new Uri(NominatimGeocodingService.DefaultBaseUrl)
        };
        using var cache1 = new NominatimGeocodingCache(TimeSpan.Zero);
        var timeoutService = new NominatimGeocodingService(
            timeoutClient,
            cache1,
            NullLogger<NominatimGeocodingService>.Instance);

        var timeoutResult = await timeoutService.SearchAsync("Tartu", 5);
        timeoutResult.Should().BeEmpty();

        using var errorHandler = new StubHttpMessageHandler(_ =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)));
        using var errorClient = new HttpClient(errorHandler)
        {
            BaseAddress = new Uri(NominatimGeocodingService.DefaultBaseUrl)
        };
        using var cache2 = new NominatimGeocodingCache(TimeSpan.Zero);
        var errorService = new NominatimGeocodingService(
            errorClient,
            cache2,
            NullLogger<NominatimGeocodingService>.Instance);

        var errorResult = await errorService.SearchAsync("Tartu", 5);
        errorResult.Should().BeEmpty();
    }

    [Fact]
    public async Task LocationsEndpoint_PersistsUpdatesAndProjectsCoordinates_AndRejectsInvalidCoordinates()
    {
        var client = CreateClient();
        var jwt = await RegisterAsync(client, $"geo-{Guid.NewGuid():N}@test.ee");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", jwt);

        var createResponse = await client.PostAsJsonAsync("api/v1/Locations", new CreateUpdateLocationModel
        {
            Country = "Estonia",
            Province = "Harju",
            City = "Tallinn",
            Address = "Viru väljak 4",
            Latitude = 59.43696,
            Longitude = 24.75353
        });

        createResponse.StatusCode.Should().Be(HttpStatusCode.Created);
        var created = await createResponse.Content.ReadFromJsonAsync<LocationModel>();
        created.Should().NotBeNull();
        created!.Latitude.Should().BeApproximately(59.43696, 0.0001);
        created.Longitude.Should().BeApproximately(24.75353, 0.0001);

        var getResponse = await client.GetAsync($"api/v1/Locations/{created.Id}");
        getResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        var fetched = await getResponse.Content.ReadFromJsonAsync<LocationModel>();
        fetched!.Latitude.Should().BeApproximately(59.43696, 0.0001);
        fetched.Longitude.Should().BeApproximately(24.75353, 0.0001);

        // Update coordinates via PUT
        var putResponse = await client.PutAsJsonAsync($"api/v1/Locations/{created.Id}", new CreateUpdateLocationModel
        {
            Id = created.Id,
            Country = "Estonia",
            Province = "Tartu",
            City = "Tartu",
            Address = "Raekoja plats 1",
            Latitude = 58.38062,
            Longitude = 26.72509
        });
        putResponse.StatusCode.Should().Be(HttpStatusCode.NoContent);

        var updated = await client.GetFromJsonAsync<LocationModel>($"api/v1/Locations/{created.Id}");
        updated!.Latitude.Should().BeApproximately(58.38062, 0.0001);
        updated.Longitude.Should().BeApproximately(26.72509, 0.0001);

        // Verify coordinates project onto TransportAdListModel
        var needResp = await client.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            StartLocationId = created.Id,
            DestinationLocation = new CreateUpdateLocationModel
            {
                Country = "Estonia",
                City = "Pärnu",
                Address = "Rüütli 14",
                Latitude = 58.38588,
                Longitude = 24.49711
            },
            PersonCount = 2,
            Price = 12,
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(3)
        });
        needResp.StatusCode.Should().Be(HttpStatusCode.Created);

        var listResp = await client.GetFromJsonAsync<PagedResult<TransportAdListModel>>("api/v1/TransportNeeds?originCity=Tartu&destinationCity=P%C3%A4rnu");
        listResp.Should().NotBeNull();
        listResp!.Items.Should().Contain(item =>
            item.StartLatitude.HasValue
            && Math.Abs(item.StartLatitude.Value - 58.38062) < 0.001
            && item.DestinationLatitude.HasValue
            && Math.Abs(item.DestinationLatitude.Value - 58.38588) < 0.001);

        var invalidRangeResponse = await client.PostAsJsonAsync("api/v1/Locations", new CreateUpdateLocationModel
        {
            Country = "Estonia",
            City = "Tallinn",
            Address = "Invalid",
            Latitude = 95.0,
            Longitude = 24.7
        });
        invalidRangeResponse.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var halfPairResponse = await client.PostAsJsonAsync("api/v1/Locations", new CreateUpdateLocationModel
        {
            Country = "Estonia",
            City = "Tallinn",
            Address = "Half Pair",
            Latitude = 59.4,
            Longitude = null
        });
        halfPairResponse.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task GeocodeEndpoint_AllowsAnonymousRequests_AndHandlesShortQuery()
    {
        using var stubFactory = _factory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<IGeocodingService>();
                services.AddSingleton<IGeocodingService>(new StubGeocodingService());
            });
        });

        using var unauthClient = stubFactory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var shortRes = await unauthClient.GetAsync("api/v1/Locations/geocode?q=a");
        shortRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var shortItems = await shortRes.Content.ReadFromJsonAsync<List<GeocodeSuggestionModel>>();
        shortItems.Should().NotBeNull();
        shortItems.Should().BeEmpty();

        var unauthRes = await unauthClient.GetAsync("api/v1/Locations/geocode?q=Tallinn");
        unauthRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var suggestions = await unauthRes.Content.ReadFromJsonAsync<List<GeocodeSuggestionModel>>();
        suggestions.Should().ContainSingle();
        suggestions![0].City.Should().Be("Tallinn");
        suggestions[0].Latitude.Should().BeApproximately(59.437, 0.0001);
        suggestions[0].Longitude.Should().BeApproximately(24.7536, 0.0001);
    }

    private sealed class StubGeocodingService : IGeocodingService
    {
        public Task<IReadOnlyList<GeocodeSuggestionModel>> SearchAsync(
            string query,
            int limit = 5,
            CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(query) || query.Trim().Length < 2)
            {
                return Task.FromResult<IReadOnlyList<GeocodeSuggestionModel>>(Array.Empty<GeocodeSuggestionModel>());
            }

            IReadOnlyList<GeocodeSuggestionModel> results =
            [
                new GeocodeSuggestionModel
                {
                    DisplayName = "Tallinn, Estonia",
                    Country = "Estonia",
                    City = "Tallinn",
                    Address = "Tallinn",
                    Latitude = 59.437,
                    Longitude = 24.7536
                }
            ];
            return Task.FromResult(results);
        }
    }

    private sealed class StubHttpMessageHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, Task<HttpResponseMessage>> _responder;

        public StubHttpMessageHandler(Func<HttpRequestMessage, Task<HttpResponseMessage>> responder)
        {
            _responder = responder;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            return _responder(request);
        }
    }
}
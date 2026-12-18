using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using RideShare.Application.DTOs.Ad;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Identity;
using RideShare.Application.DTOs.Location;
using RideShare.Application.DTOs.Transport;
using RideShare.Application.DTOs.TransportNeed;
using RideShare.Application.DTOs.TransportOffer;
using RideShare.Application.DTOs.Vehicle;
using RideShare.IntegrationTests.Factories;
using RideShare.IntegrationTests.Helpers;
using Xunit;

namespace RideShare.IntegrationTests.Tests;

public class TransportSuggestionsIntegrationTests : IClassFixture<RideShareWebApplicationFactory>
{
    private readonly RideShareWebApplicationFactory _factory;

    public TransportSuggestionsIntegrationTests(RideShareWebApplicationFactory factory)
    {
        _factory = factory;
    }

    private HttpClient CreateClient() =>
        _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    private async Task<string> RegisterAsync(HttpClient client, string email, string firstName = "Test")
    {
        var resp = await client.PostAsJsonAsync("api/v1/Account/Register", new Register
        {
            Email = email,
            Password = "Password1!",
            PasswordConfirmation = "Password1!",
            FirstName = firstName,
            LastName = "User"
        });
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        await _factory.ConfirmUserEmailAsync(email);
        return (await resp.Content.ReadFromJsonAsync<JwtResponse>())!.Token;
    }

    private static async Task<Guid> GetUserIdAsync(HttpClient client)
    {
        var resp = await client.GetAsync("api/v1/Account/Profile");
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        var profile = await resp.Content.ReadFromJsonAsync<UserProfile>();
        return profile!.Id;
    }

    [Fact]
    public async Task GetSuggestions_EnforcesAuthValidationAndOppositeSideWindowSeatBlockRules()
    {
        using var anon = CreateClient();
        using var rider = CreateClient();
        using var driver1 = CreateClient();
        using var driver2 = CreateClient();
        using var blockedDriver = CreateClient();

        (await anon.GetAsync($"api/v1/Transports/suggestions?adType=Need&adId={Guid.NewGuid()}"))
            .StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        rider.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            await RegisterAsync(rider, $"sug-rider-{Guid.NewGuid():N}@rideshare.ee", "Rider"));
        driver1.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            await RegisterAsync(driver1, $"sug-drv1-{Guid.NewGuid():N}@rideshare.ee", "Driver1"));
        driver2.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            await RegisterAsync(driver2, $"sug-drv2-{Guid.NewGuid():N}@rideshare.ee", "Driver2"));
        blockedDriver.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            await RegisterAsync(blockedDriver, $"sug-blk-{Guid.NewGuid():N}@rideshare.ee", "Blocked"));

        var blockedDriverId = await GetUserIdAsync(blockedDriver);
        (await rider.PostAsJsonAsync("api/v1/Account/Blocks", new CreateUserBlockRequest { BlockedUserId = blockedDriverId }))
            .StatusCode.Should().Be(HttpStatusCode.Created);

        // Validation errors
        (await rider.GetAsync("api/v1/Transports/suggestions"))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await rider.GetAsync($"api/v1/Transports/suggestions?adType=Need"))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await rider.GetAsync($"api/v1/Transports/suggestions?adId={Guid.NewGuid()}"))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await rider.GetAsync($"api/v1/Transports/suggestions?adType=Any&adId={Guid.NewGuid()}"))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await rider.GetAsync($"api/v1/Transports/suggestions?adType=Need&adId={Guid.Empty}"))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var tag = Guid.NewGuid().ToString("N")[..6];
        var originCity = $"Tallinn-{tag}";
        var destCity = $"Tartu-{tag}";
        var anchorTime = DateTime.UtcNow.AddDays(3);

        // Rider posts a 2-person Need
        var needResp = await rider.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = originCity, Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = destCity, Address = "Raekoja 1" },
            PersonCount = 2,
            Price = 10m,
            IsAd = true,
            StartAt = anchorTime
        });
        needResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var need = (await needResp.Content.ReadFromJsonAsync<TransportNeedModel>())!;

        // 1. Matching offer within +6h with 3 seats (SHOULD match)
        var matchingOfferResp = await driver1.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = originCity, Address = "A 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = destCity, Address = "B 1" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Skoda", Model = "Octavia", Number = "111SUG" },
            AvailableSeatCount = 3,
            Price = 12m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = anchorTime.AddHours(6)
        });
        matchingOfferResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var matchingOffer = (await matchingOfferResp.Content.ReadFromJsonAsync<TransportOfferModel>())!;

        // 2. Offer outside +/-12h window (+13h) (must NOT match)
        (await driver1.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = originCity, Address = "A 2" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = destCity, Address = "B 2" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Skoda", Model = "Octavia", Number = "222OUT" },
            AvailableSeatCount = 3,
            Price = 12m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = anchorTime.AddHours(13)
        })).StatusCode.Should().Be(HttpStatusCode.Created);

        // 3. Offer with only 1 seat (< Need.PersonCount 2) (must NOT match)
        (await driver2.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = originCity, Address = "A 3" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = destCity, Address = "B 3" },
            Vehicle = new CreateUpdateVehicleModel { Make = "VW", Model = "Passat", Number = "333ONE" },
            AvailableSeatCount = 1,
            Price = 11m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = anchorTime.AddHours(-2)
        })).StatusCode.Should().Be(HttpStatusCode.Created);

        // 4. Offer from blocked user (must NOT match)
        (await blockedDriver.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = originCity, Address = "A 4" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = destCity, Address = "B 4" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Opel", Model = "Astra", Number = "444BLK" },
            AvailableSeatCount = 4,
            Price = 10m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = anchorTime.AddHours(1)
        })).StatusCode.Should().Be(HttpStatusCode.Created);

        // 5. Rider's own offer on same route (must NOT match)
        (await rider.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = originCity, Address = "A 5" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = destCity, Address = "B 5" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Ford", Model = "Focus", Number = "555OWN" },
            AvailableSeatCount = 4,
            Price = 10m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = anchorTime.AddHours(1)
        })).StatusCode.Should().Be(HttpStatusCode.Created);

        // 6. Full offer (booked completely by driver2 -> RemainingSeatCount == 0) (must NOT match)
        var fullOfferResp = await driver2.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = originCity, Address = "A 6" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = destCity, Address = "B 6" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Audi", Model = "A6", Number = "666FUL" },
            AvailableSeatCount = 2,
            Price = 12m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = anchorTime.AddHours(2)
        });
        fullOfferResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var fullOffer = (await fullOfferResp.Content.ReadFromJsonAsync<TransportOfferModel>())!;

        var reqResp = await driver1.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{fullOffer.Id}",
            new RequestForOfferRequest { PersonCount = 2 });
        reqResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var match = (await reqResp.Content.ReadFromJsonAsync<TransportMatchModel>())!;
        (await driver2.PostAsync($"api/v1/Transports/{match.Id}/accept", null)).StatusCode.Should().Be(HttpStatusCode.OK);

        // Suggestions for Need returns only matchingOffer
        var needSuggestionsResp = await rider.GetAsync(
            $"api/v1/Transports/suggestions?adType=Need&adId={need.Id}");
        needSuggestionsResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var needSuggestions = (await needSuggestionsResp.Content.ReadFromJsonAsync<PagedResult<TransportAdListModel>>())!;
        needSuggestions.TotalCount.Should().Be(1);
        needSuggestions.Items.Should().ContainSingle(x => x.Id == matchingOffer.Id);

        // Suggestions for matchingOffer (3 seats) returns Rider's 2-person Need
        var offerSuggestionsResp = await driver1.GetAsync(
            $"api/v1/Transports/suggestions?adType=Offer&adId={matchingOffer.Id}");
        offerSuggestionsResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var offerSuggestions = (await offerSuggestionsResp.Content.ReadFromJsonAsync<PagedResult<TransportAdListModel>>())!;
        offerSuggestions.TotalCount.Should().Be(1);
        offerSuggestions.Items.Should().ContainSingle(x => x.Id == need.Id);

        // Suggestions for fullOffer returns empty
        var fullSuggestionsResp = await driver2.GetAsync(
            $"api/v1/Transports/suggestions?adType=Offer&adId={fullOffer.Id}");
        fullSuggestionsResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var fullSuggestions = (await fullSuggestionsResp.Content.ReadFromJsonAsync<PagedResult<TransportAdListModel>>())!;
        fullSuggestions.TotalCount.Should().Be(0);
    }
}
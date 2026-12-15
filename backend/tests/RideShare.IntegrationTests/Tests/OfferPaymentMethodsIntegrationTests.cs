using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using RideShare.Application.DTOs.Ad;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Identity;
using RideShare.Application.DTOs.Location;
using RideShare.Application.DTOs.Transport;
using RideShare.Application.DTOs.TransportOffer;
using RideShare.Application.DTOs.Vehicle;
using RideShare.Infrastructure.Persistence;
using RideShare.IntegrationTests.Factories;
using RideShare.IntegrationTests.Helpers;
using Xunit;

namespace RideShare.IntegrationTests.Tests;

public class OfferPaymentMethodsIntegrationTests : IClassFixture<RideShareWebApplicationFactory>
{
    private readonly RideShareWebApplicationFactory _factory;

    public OfferPaymentMethodsIntegrationTests(RideShareWebApplicationFactory factory)
    {
        _factory = factory;
    }

    private HttpClient CreateClient() =>
        _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    private async Task<string> RegisterAsync(
        HttpClient client,
        string email,
        string firstName,
        string lastName)
    {
        var resp = await client.PostAsJsonAsync("api/v1/Account/Register", new Register
        {
            Email = email,
            Password = "Password1!",
            PasswordConfirmation = "Password1!",
            FirstName = firstName,
            LastName = lastName,
            PhoneNumber = "+372 5550 0000"
        });
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        await _factory.ConfirmUserEmailAsync(email);
        var jwt = await resp.Content.ReadFromJsonAsync<JwtResponse>();
        return jwt!.Token;
    }

    private static CreateUpdateTransportOfferModel BuildOffer(
        string originCity,
        string destCity,
        decimal price,
        List<string>? acceptedPaymentMethods,
        string? paymentInstructions = null) => new()
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = originCity, Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = destCity, Address = "Raekoja 1" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Skoda", Model = "Octavia", Number = "123PAY" },
            AvailableSeatCount = 3,
            Price = price,
            AcceptedPaymentMethods = acceptedPaymentMethods,
            PaymentInstructions = paymentInstructions,
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(4)
        };

    [Fact]
    public async Task CreateAndUpdateOffer_ValidatePaymentMethodsAndInstructions_AndFreeRideAllowsEmpty()
    {
        using var driverClient = CreateClient();
        var token = await RegisterAsync(driverClient, $"pay-val-{Guid.NewGuid():N}@rideshare.ee", "Driver", "Pay");
        driverClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        // Paid offer without payment method -> 400 ValidationProblemDetails
        var missingMethodResp = await driverClient.PostAsJsonAsync(
            "api/v1/TransportOffers",
            BuildOffer("Tallinn", "Tartu", 15m, null));
        missingMethodResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        missingMethodResp.Content.Headers.ContentType?.MediaType.Should().Be("application/problem+json");
        var missingProblem = await missingMethodResp.Content.ReadFromJsonAsync<ValidationProblemDetails>();
        missingProblem!.Errors.Should().ContainKey("AcceptedPaymentMethods");

        // Paid offer with instructions > 300 chars -> 400 ValidationProblemDetails
        var tooLongResp = await driverClient.PostAsJsonAsync(
            "api/v1/TransportOffers",
            BuildOffer("Tallinn", "Tartu", 15m, ["BankTransfer"], new string('a', 301)));
        tooLongResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var tooLongProblem = await tooLongResp.Content.ReadFromJsonAsync<ValidationProblemDetails>();
        tooLongProblem!.Errors.Should().ContainKey("PaymentInstructions");

        // Free offer (Price == 0) with empty payment methods -> 201 Created
        var freeResp = await driverClient.PostAsJsonAsync(
            "api/v1/TransportOffers",
            BuildOffer("Tallinn", "Rapla", 0m, []));
        freeResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var freeOffer = (await freeResp.Content.ReadFromJsonAsync<TransportOfferModel>())!;
        freeOffer.AcceptedPaymentMethods.Should().BeEmpty();
        freeOffer.PaymentInstructions.Should().BeNull();

        // Update free offer to paid offer without payment methods -> 400
        var badUpdateResp = await driverClient.PutAsJsonAsync(
            $"api/v1/TransportOffers/{freeOffer.Id}",
            new UpdateTransportOfferRequest
            {
                Id = freeOffer.Id,
                StartLocationId = freeOffer.StartLocationId,
                DestinationLocationId = freeOffer.DestinationLocationId,
                VehicleId = freeOffer.VehicleId,
                AvailableSeatCount = 3,
                Price = 10m,
                AcceptedPaymentMethods = [],
                StartAt = freeOffer.StartAt
            });
        badUpdateResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Update to Cash + BankTransfer with valid instructions -> 204 NoContent
        var validUpdateResp = await driverClient.PutAsJsonAsync(
            $"api/v1/TransportOffers/{freeOffer.Id}",
            new UpdateTransportOfferRequest
            {
                Id = freeOffer.Id,
                StartLocationId = freeOffer.StartLocationId,
                DestinationLocationId = freeOffer.DestinationLocationId,
                VehicleId = freeOffer.VehicleId,
                AvailableSeatCount = 3,
                Price = 10m,
                AcceptedPaymentMethods = ["Cash", "BankTransfer"],
                PaymentInstructions = "  EE123456789012345678 (Jaan Tamm)  ",
                StartAt = freeOffer.StartAt
            });
        validUpdateResp.StatusCode.Should().Be(HttpStatusCode.NoContent);

        var updated = (await driverClient.GetFromJsonAsync<TransportOfferModel>($"api/v1/TransportOffers/{freeOffer.Id}"))!;
        updated.AcceptedPaymentMethods.Should().Equal("Cash", "BankTransfer");
        updated.PaymentInstructions.Should().Be("EE123456789012345678 (Jaan Tamm)");
    }

    [Fact]
    public async Task PaymentInstructions_ArePiiGatedAcrossOfferMatchAndSchedule_UntilAccepted()
    {
        using var anonClient = CreateClient();
        using var driverClient = CreateClient();
        using var passengerClient = CreateClient();
        using var declinedClient = CreateClient();
        using var cancelledClient = CreateClient();

        var driverToken = await RegisterAsync(driverClient, $"pay-drv-{Guid.NewGuid():N}@rideshare.ee", "Jaan", "Tamm");
        var passengerToken = await RegisterAsync(passengerClient, $"pay-p1-{Guid.NewGuid():N}@rideshare.ee", "Kati", "Kask");
        var declinedToken = await RegisterAsync(declinedClient, $"pay-p2-{Guid.NewGuid():N}@rideshare.ee", "Mati", "Mets");
        var cancelledToken = await RegisterAsync(cancelledClient, $"pay-p3-{Guid.NewGuid():N}@rideshare.ee", "Liis", "Lepp");

        driverClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", driverToken);
        passengerClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", passengerToken);
        declinedClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", declinedToken);
        cancelledClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", cancelledToken);

        const string secretIban = "EE382200221012345678 Jaan Tamm";
        var cityTag = Guid.NewGuid().ToString("N")[..6];
        var originCity = $"Tallinn-{cityTag}";

        var createResp = await driverClient.PostAsJsonAsync(
            "api/v1/TransportOffers",
            BuildOffer(originCity, "Tartu", 18m, ["Cash", "BankTransfer"], secretIban));
        createResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var offer = (await createResp.Content.ReadFromJsonAsync<TransportOfferModel>())!;
        offer.AcceptedPaymentMethods.Should().Equal("Cash", "BankTransfer");
        offer.PaymentInstructions.Should().Be(secretIban);

        // Public list JSON returns acceptedPaymentMethods and never exposes paymentInstructions
        var listJson = await anonClient.GetStringAsync($"api/v1/TransportOffers?originCity={originCity}");
        listJson.Should().NotContain(secretIban);
        listJson.ToLowerInvariant().Should().NotContain("paymentinstructions");
        using (var doc = JsonDocument.Parse(listJson))
        {
            var firstItem = doc.RootElement.GetProperty("items")[0];
            var methods = firstItem.GetProperty("acceptedPaymentMethods").EnumerateArray().Select(e => e.GetString()).ToArray();
            methods.Should().Equal("Cash", "BankTransfer");
        }

        // Anonymous detail sees acceptedPaymentMethods, NOT paymentInstructions
        var anonOffer = (await anonClient.GetFromJsonAsync<TransportOfferModel>($"api/v1/TransportOffers/{offer.Id}"))!;
        anonOffer.AcceptedPaymentMethods.Should().Equal("Cash", "BankTransfer");
        anonOffer.PaymentInstructions.Should().BeNull();

        // Owner open schedule sees acceptedPaymentMethods AND paymentInstructions
        var ownerOpenSchedule = (await driverClient.GetFromJsonAsync<PagedResult<ScheduleItemModel>>("api/v1/Transports/schedule/paged"))!;
        var openItem = ownerOpenSchedule.Items.Should().ContainSingle(s => s.TargetAdId == offer.Id).Subject;
        openItem.AcceptedPaymentMethods.Should().Equal("Cash", "BankTransfer");
        openItem.PaymentInstructions.Should().Be(secretIban);

        // Passengers submit requests -> Submitted status must keep paymentInstructions masked
        var p1Req = (await (await passengerClient.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{offer.Id}",
            new RequestForOfferRequest { PersonCount = 1, Price = 18m })).Content.ReadFromJsonAsync<TransportMatchModel>())!;
        p1Req.Status.Should().Be("Submitted");
        p1Req.AcceptedPaymentMethods.Should().Equal("Cash", "BankTransfer");
        p1Req.PaymentInstructions.Should().BeNull();

        var p2Req = (await (await declinedClient.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{offer.Id}",
            new RequestForOfferRequest { PersonCount = 1, Price = 18m })).Content.ReadFromJsonAsync<TransportMatchModel>())!;

        var p3Req = (await (await cancelledClient.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{offer.Id}",
            new RequestForOfferRequest { PersonCount = 1, Price = 18m })).Content.ReadFromJsonAsync<TransportMatchModel>())!;

        // Submitted passenger checking offer detail, single match, my-matches, and schedule -> paymentInstructions == null
        var p1OfferWhileSubmitted = (await passengerClient.GetFromJsonAsync<TransportOfferModel>($"api/v1/TransportOffers/{offer.Id}"))!;
        p1OfferWhileSubmitted.PaymentInstructions.Should().BeNull();

        var p1MatchWhileSubmitted = (await passengerClient.GetFromJsonAsync<TransportMatchModel>($"api/v1/Transports/{p1Req.Id}"))!;
        p1MatchWhileSubmitted.AcceptedPaymentMethods.Should().Equal("Cash", "BankTransfer");
        p1MatchWhileSubmitted.PaymentInstructions.Should().BeNull();

        var p1ForOfferWhileSubmitted = (await passengerClient.GetFromJsonAsync<PagedResult<TransportMatchModel>>($"api/v1/Transports/for-offer/{offer.Id}"))!;
        p1ForOfferWhileSubmitted.Items.Single(m => m.Id == p1Req.Id).PaymentInstructions.Should().BeNull();

        var p1ScheduleWhileSubmitted = (await passengerClient.GetFromJsonAsync<PagedResult<ScheduleItemModel>>("api/v1/Transports/schedule/paged"))!;
        var p1SchedSubmitted = p1ScheduleWhileSubmitted.Items.Single(s => s.Id == p1Req.Id);
        p1SchedSubmitted.AcceptedPaymentMethods.Should().Equal("Cash", "BankTransfer");
        p1SchedSubmitted.PaymentInstructions.Should().BeNull();

        // Decline p2 and cancel p3 -> paymentInstructions remain null across offer detail, match, and schedule
        (await driverClient.PostAsync($"api/v1/Transports/{p2Req.Id}/decline", null)).StatusCode.Should().Be(HttpStatusCode.OK);
        var p2MatchDeclined = (await declinedClient.GetFromJsonAsync<TransportMatchModel>($"api/v1/Transports/{p2Req.Id}"))!;
        p2MatchDeclined.Status.Should().Be("Denied");
        p2MatchDeclined.PaymentInstructions.Should().BeNull();
        (await declinedClient.GetFromJsonAsync<TransportOfferModel>($"api/v1/TransportOffers/{offer.Id}"))!
            .PaymentInstructions.Should().BeNull();
        var p2SchedDeclined = (await declinedClient.GetFromJsonAsync<PagedResult<ScheduleItemModel>>(
            "api/v1/Transports/schedule/paged?timeframe=all&status=CancelledOrDenied"))!;
        p2SchedDeclined.Items.Single(s => s.Id == p2Req.Id).PaymentInstructions.Should().BeNull();

        (await cancelledClient.PostAsJsonAsync($"api/v1/Transports/{p3Req.Id}/cancel", new CancelTransportRequest { Reason = "Changed plans" }))
            .StatusCode.Should().Be(HttpStatusCode.OK);
        var p3MatchCancelled = (await cancelledClient.GetFromJsonAsync<TransportMatchModel>($"api/v1/Transports/{p3Req.Id}"))!;
        p3MatchCancelled.Status.Should().Be("Cancelled");
        p3MatchCancelled.PaymentInstructions.Should().BeNull();
        (await cancelledClient.GetFromJsonAsync<TransportOfferModel>($"api/v1/TransportOffers/{offer.Id}"))!
            .PaymentInstructions.Should().BeNull();

        // Owner viewing for-offer sees their own paymentInstructions
        var ownerMatches = (await driverClient.GetFromJsonAsync<PagedResult<TransportMatchModel>>($"api/v1/Transports/for-offer/{offer.Id}"))!;
        ownerMatches.Items.Should().Contain(m => m.Id == p1Req.Id && m.PaymentInstructions == secretIban);

        // Accept p1 -> unlocks paymentInstructions across TransportOfferModel, TransportMatchModel, and ScheduleItemModel
        var acceptResp = await driverClient.PostAsync($"api/v1/Transports/{p1Req.Id}/accept", null);
        acceptResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var acceptedMatch = (await acceptResp.Content.ReadFromJsonAsync<TransportMatchModel>())!;
        acceptedMatch.Status.Should().Be("Accepted");
        acceptedMatch.ContactUnlocked.Should().BeTrue();
        acceptedMatch.AcceptedPaymentMethods.Should().Equal("Cash", "BankTransfer");
        acceptedMatch.PaymentInstructions.Should().Be(secretIban);

        var p1OfferAccepted = (await passengerClient.GetFromJsonAsync<TransportOfferModel>($"api/v1/TransportOffers/{offer.Id}"))!;
        p1OfferAccepted.ContactUnlocked.Should().BeTrue();
        p1OfferAccepted.AcceptedPaymentMethods.Should().Equal("Cash", "BankTransfer");
        p1OfferAccepted.PaymentInstructions.Should().Be(secretIban);

        var p1MatchAccepted = (await passengerClient.GetFromJsonAsync<TransportMatchModel>($"api/v1/Transports/{p1Req.Id}"))!;
        p1MatchAccepted.PaymentInstructions.Should().Be(secretIban);

        var p1ForOfferAccepted = (await passengerClient.GetFromJsonAsync<PagedResult<TransportMatchModel>>($"api/v1/Transports/for-offer/{offer.Id}"))!;
        p1ForOfferAccepted.Items.Single(m => m.Id == p1Req.Id).PaymentInstructions.Should().Be(secretIban);

        var p1SchedAccepted = (await passengerClient.GetFromJsonAsync<PagedResult<ScheduleItemModel>>("api/v1/Transports/schedule/paged"))!;
        var schedItem = p1SchedAccepted.Items.Single(s => s.Id == p1Req.Id);
        schedItem.AcceptedPaymentMethods.Should().Equal("Cash", "BankTransfer");
        schedItem.PaymentInstructions.Should().Be(secretIban);

        // Completed match retains reveal
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var entity = await db.Transports.SingleAsync(t => t.Id == p1Req.Id);
            entity.Complete();
            await db.SaveChangesAsync();
        }

        (await passengerClient.GetFromJsonAsync<TransportOfferModel>($"api/v1/TransportOffers/{offer.Id}"))!
            .PaymentInstructions.Should().Be(secretIban);
        (await passengerClient.GetFromJsonAsync<TransportMatchModel>($"api/v1/Transports/{p1Req.Id}"))!
            .PaymentInstructions.Should().Be(secretIban);
    }

    [Fact]
    public async Task SearchOffers_FiltersByPaymentMethod_AndRejectsInvalidValuesWith400()
    {
        using var driverClient = CreateClient();
        var token = await RegisterAsync(driverClient, $"pay-flt-{Guid.NewGuid():N}@rideshare.ee", "Filter", "Driver");
        driverClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var tag = Guid.NewGuid().ToString("N")[..6];
        var originCity = $"Pärnu-{tag}";

        var cashOnly = await (await driverClient.PostAsJsonAsync(
            "api/v1/TransportOffers",
            BuildOffer(originCity, "Tartu", 10m, ["Cash"]))).Content.ReadFromJsonAsync<TransportOfferModel>();
        var bankOnly = await (await driverClient.PostAsJsonAsync(
            "api/v1/TransportOffers",
            BuildOffer(originCity, "Tartu", 12m, ["BankTransfer"], "EE0001"))).Content.ReadFromJsonAsync<TransportOfferModel>();
        var both = await (await driverClient.PostAsJsonAsync(
            "api/v1/TransportOffers",
            BuildOffer(originCity, "Tartu", 14m, ["Cash", "BankTransfer"], "EE0002"))).Content.ReadFromJsonAsync<TransportOfferModel>();
        var freeNone = await (await driverClient.PostAsJsonAsync(
            "api/v1/TransportOffers",
            BuildOffer(originCity, "Tartu", 0m, []))).Content.ReadFromJsonAsync<TransportOfferModel>();

        var cashResults = (await driverClient.GetFromJsonAsync<PagedResult<TransportAdListModel>>(
            $"api/v1/TransportOffers?originCity={originCity}&paymentMethod=Cash"))!;
        cashResults.Items.Select(x => x.Id).Should().BeEquivalentTo([cashOnly!.Id, both!.Id]);

        var bankResults = (await driverClient.GetFromJsonAsync<PagedResult<TransportAdListModel>>(
            $"api/v1/TransportOffers?originCity={originCity}&paymentMethod=BankTransfer"))!;
        bankResults.Items.Select(x => x.Id).Should().BeEquivalentTo([bankOnly!.Id, both!.Id]);

        var allResults = (await driverClient.GetFromJsonAsync<PagedResult<TransportAdListModel>>(
            $"api/v1/TransportOffers?originCity={originCity}"))!;
        allResults.Items.Select(x => x.Id).Should().BeEquivalentTo([cashOnly.Id, bankOnly.Id, both.Id, freeNone!.Id]);

        // Invalid paymentMethod -> 400 ValidationProblemDetails
        var invalidResp = await driverClient.GetAsync($"api/v1/TransportOffers?originCity={originCity}&paymentMethod=Crypto");
        invalidResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        invalidResp.Content.Headers.ContentType?.MediaType.Should().Be("application/problem+json");
        var problem = await invalidResp.Content.ReadFromJsonAsync<ValidationProblemDetails>();
        problem!.Errors.Should().ContainKey("PaymentMethod");

        var numericResp = await driverClient.GetAsync($"api/v1/TransportOffers?originCity={originCity}&paymentMethod=1");
        numericResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }
}
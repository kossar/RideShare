using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Identity;
using RideShare.Application.DTOs.Location;
using RideShare.Application.DTOs.Transport;
using RideShare.Application.DTOs.TransportNeed;
using RideShare.Application.DTOs.TransportOffer;
using RideShare.Application.DTOs.Vehicle;
using RideShare.Domain.Enums;
using RideShare.Infrastructure.Persistence;
using RideShare.IntegrationTests.Factories;
using RideShare.IntegrationTests.Helpers;
using Xunit;

namespace RideShare.IntegrationTests.Tests;

public class ContactPiiGatingTests : IClassFixture<RideShareWebApplicationFactory>
{
    private readonly RideShareWebApplicationFactory _factory;

    public ContactPiiGatingTests(RideShareWebApplicationFactory factory)
    {
        _factory = factory;
    }

    private HttpClient CreateClient() =>
        _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    private async Task<string> RegisterAsync(
        HttpClient client,
        string email,
        string phone,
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
            PhoneNumber = phone
        });
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        await _factory.ConfirmUserEmailAsync(email);
        var jwt = await resp.Content.ReadFromJsonAsync<JwtResponse>();
        return jwt!.Token;
    }

    [Fact]
    public async Task TransportOffer_AndForOfferMatches_GateContactPiiAddressAndPlate_UntilAcceptedOrCompleted()
    {
        using var driverClient = CreateClient();
        using var passengerClient = CreateClient();
        using var declinedPassengerClient = CreateClient();
        using var bystanderClient = CreateClient();

        var driverEmail = $"pii-drv-{Guid.NewGuid():N}@rideshare.ee";
        var driverPhone = "+372 5111 0001";
        var passengerEmail = $"pii-p1-{Guid.NewGuid():N}@rideshare.ee";
        var passengerPhone = "+372 5111 0002";
        var declinedEmail = $"pii-p2-{Guid.NewGuid():N}@rideshare.ee";
        var declinedPhone = "+372 5111 0003";

        var driverToken = await RegisterAsync(driverClient, driverEmail, driverPhone, "Jaan", "Tamm");
        var passengerToken = await RegisterAsync(passengerClient, passengerEmail, passengerPhone, "Kati", "Kask");
        var declinedToken = await RegisterAsync(declinedPassengerClient, declinedEmail, declinedPhone, "Mati", "Mets");
        var bystanderToken = await RegisterAsync(bystanderClient, $"pii-bys-{Guid.NewGuid():N}@rideshare.ee", "+372 5111 0004", "Peeter", "Paju");

        driverClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", driverToken);
        passengerClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", passengerToken);
        declinedPassengerClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", declinedToken);
        bystanderClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", bystanderToken);

        var offerResp = await driverClient.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel
            {
                Country = "Estonia",
                Province = "Harjumaa",
                City = "Tallinn",
                Address = "Secret Driver Street 42"
            },
            DestinationLocation = new CreateUpdateLocationModel
            {
                Country = "Estonia",
                Province = "Tartumaa",
                City = "Tartu",
                Address = "Secret Dropoff Alley 9"
            },
            Vehicle = new CreateUpdateVehicleModel
            {
                Make = "Skoda",
                Model = "Octavia",
                Number = "999SEC"
            },
            AvailableSeatCount = 3,
            Price = 15m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(3)
        });
        offerResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var offer = await offerResp.Content.ReadFromJsonAsync<TransportOfferModel>();

        // 1. Owner always sees unlocked contact details, exact addresses, and license plate
        var ownerOffer = await (await driverClient.GetAsync($"api/v1/TransportOffers/{offer!.Id}"))
            .Content.ReadFromJsonAsync<TransportOfferModel>();
        ownerOffer!.IsOwner.Should().BeTrue();
        ownerOffer.ContactUnlocked.Should().BeTrue();
        ownerOffer.Poster!.ContactUnlocked.Should().BeTrue();
        ownerOffer.Poster.Email.Should().Be(driverEmail);
        ownerOffer.Poster.PhoneNumber.Should().Be(driverPhone);
        ownerOffer.StartLocation!.Address.Should().Be("Secret Driver Street 42");
        ownerOffer.DestinationLocation!.Address.Should().Be("Secret Dropoff Alley 9");
        ownerOffer.Vehicle!.Number.Should().Be("999SEC");

        // 2. Non-participant bystander cannot read poster email, phone, exact addresses, or plate
        var bystanderOffer = await (await bystanderClient.GetAsync($"api/v1/TransportOffers/{offer.Id}"))
            .Content.ReadFromJsonAsync<TransportOfferModel>();
        bystanderOffer!.IsOwner.Should().BeFalse();
        bystanderOffer.ContactUnlocked.Should().BeFalse();
        bystanderOffer.Poster!.ContactUnlocked.Should().BeFalse();
        bystanderOffer.Poster.Email.Should().BeNull();
        bystanderOffer.Poster.PhoneNumber.Should().BeNull();
        bystanderOffer.StartLocation!.City.Should().Be("Tallinn");
        bystanderOffer.StartLocation.Address.Should().BeNull();
        bystanderOffer.DestinationLocation!.City.Should().Be("Tartu");
        bystanderOffer.DestinationLocation.Address.Should().BeNull();
        bystanderOffer.Vehicle!.Make.Should().Be("Skoda");
        bystanderOffer.Vehicle.Model.Should().Be("Octavia");
        bystanderOffer.Vehicle.Number.Should().BeNull();

        // 3. Passenger submits a request (Status = Submitted) -> PII & plate remain gated across all endpoints
        var reqResp = await passengerClient.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{offer.Id}",
            new RequestForOfferRequest { PersonCount = 1, Price = 15m });
        reqResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var submittedMatch = await reqResp.Content.ReadFromJsonAsync<TransportMatchModel>();
        submittedMatch!.ContactUnlocked.Should().BeFalse();
        submittedMatch.Submitter!.ContactUnlocked.Should().BeFalse();
        submittedMatch.Submitter.Email.Should().BeNull();
        submittedMatch.Submitter.PhoneNumber.Should().BeNull();
        submittedMatch.Vehicle!.Number.Should().BeNull();

        var declinedReqResp = await declinedPassengerClient.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{offer.Id}",
            new RequestForOfferRequest { PersonCount = 1, Price = 15m });
        declinedReqResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var toDeclineMatch = await declinedReqResp.Content.ReadFromJsonAsync<TransportMatchModel>();

        // Passenger with Submitted match cannot read driver PII/address/plate via offer detail, for-offer, or schedule
        var passengerOfferWhileSubmitted = await (await passengerClient.GetAsync($"api/v1/TransportOffers/{offer.Id}"))
            .Content.ReadFromJsonAsync<TransportOfferModel>();
        passengerOfferWhileSubmitted!.ContactUnlocked.Should().BeFalse();
        passengerOfferWhileSubmitted.Poster!.Email.Should().BeNull();
        passengerOfferWhileSubmitted.Poster.PhoneNumber.Should().BeNull();
        passengerOfferWhileSubmitted.StartLocation!.Address.Should().BeNull();
        passengerOfferWhileSubmitted.DestinationLocation!.Address.Should().BeNull();
        passengerOfferWhileSubmitted.Vehicle!.Number.Should().BeNull();

        var passengerScheduleWhileSubmitted = await (await passengerClient.GetAsync("api/v1/Transports/schedule"))
            .Content.ReadFromJsonAsync<PagedResult<ScheduleItemModel>>();
        passengerScheduleWhileSubmitted!.Items.Should().ContainSingle(s => s.Id == submittedMatch.Id);
        passengerScheduleWhileSubmitted.Items.Single(s => s.Id == submittedMatch.Id).OriginAddress.Should().BeEmpty();

        var passengerPagedScheduleWhileSubmitted = await (await passengerClient.GetAsync("api/v1/Transports/schedule/paged"))
            .Content.ReadFromJsonAsync<PagedResult<ScheduleItemModel>>();
        passengerPagedScheduleWhileSubmitted!.Items.Should().ContainSingle(s => s.Id == submittedMatch.Id);
        passengerPagedScheduleWhileSubmitted.Items.Single(s => s.Id == submittedMatch.Id).OriginAddress.Should().BeEmpty();

        // Driver owner viewing Submitted matches on for-offer cannot read submitter email/phone or plate either
        var ownerMatchesWhileSubmitted = await (await driverClient.GetAsync($"api/v1/Transports/for-offer/{offer.Id}"))
            .Content.ReadFromJsonAsync<PagedResult<TransportMatchModel>>();
        ownerMatchesWhileSubmitted!.Items.Should().HaveCount(2);
        ownerMatchesWhileSubmitted.Items.Should().AllSatisfy(m =>
        {
            m.ContactUnlocked.Should().BeFalse();
            m.Submitter!.ContactUnlocked.Should().BeFalse();
            m.Submitter.Email.Should().BeNull();
            m.Submitter.PhoneNumber.Should().BeNull();
            m.Vehicle!.Number.Should().BeNull();
        });

        // 4. Denied match remains gated
        var declineResp = await driverClient.PostAsync($"api/v1/Transports/{toDeclineMatch!.Id}/decline", null);
        declineResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var declinedMatch = await declineResp.Content.ReadFromJsonAsync<TransportMatchModel>();
        declinedMatch!.Status.Should().Be("Denied");
        declinedMatch.ContactUnlocked.Should().BeFalse();
        declinedMatch.Submitter!.Email.Should().BeNull();
        declinedMatch.Submitter.PhoneNumber.Should().BeNull();
        declinedMatch.Vehicle!.Number.Should().BeNull();

        var declinedOfferDetail = await (await declinedPassengerClient.GetAsync($"api/v1/TransportOffers/{offer.Id}"))
            .Content.ReadFromJsonAsync<TransportOfferModel>();
        declinedOfferDetail!.ContactUnlocked.Should().BeFalse();
        declinedOfferDetail.Poster!.Email.Should().BeNull();
        declinedOfferDetail.Poster.PhoneNumber.Should().BeNull();
        declinedOfferDetail.StartLocation!.Address.Should().BeNull();
        declinedOfferDetail.Vehicle!.Number.Should().BeNull();

        // 5. Accepted match unlocks poster & submitter PII, exact addresses, plate, and schedule OriginAddress
        var acceptResp = await driverClient.PostAsync($"api/v1/Transports/{submittedMatch.Id}/accept", null);
        acceptResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var acceptedMatch = await acceptResp.Content.ReadFromJsonAsync<TransportMatchModel>();
        acceptedMatch!.Status.Should().Be("Accepted");
        acceptedMatch.ContactUnlocked.Should().BeTrue();
        acceptedMatch.Submitter!.ContactUnlocked.Should().BeTrue();
        acceptedMatch.Submitter.Email.Should().Be(passengerEmail);
        acceptedMatch.Submitter.PhoneNumber.Should().Be(passengerPhone);
        acceptedMatch.Vehicle!.Number.Should().Be("999SEC");

        var passengerOfferAfterAccept = await (await passengerClient.GetAsync($"api/v1/TransportOffers/{offer.Id}"))
            .Content.ReadFromJsonAsync<TransportOfferModel>();
        passengerOfferAfterAccept!.ContactUnlocked.Should().BeTrue();
        passengerOfferAfterAccept.Poster!.ContactUnlocked.Should().BeTrue();
        passengerOfferAfterAccept.Poster.Email.Should().Be(driverEmail);
        passengerOfferAfterAccept.Poster.PhoneNumber.Should().Be(driverPhone);
        passengerOfferAfterAccept.StartLocation!.Address.Should().Be("Secret Driver Street 42");
        passengerOfferAfterAccept.DestinationLocation!.Address.Should().Be("Secret Dropoff Alley 9");
        passengerOfferAfterAccept.Vehicle!.Number.Should().Be("999SEC");

        var passengerScheduleAfterAccept = await (await passengerClient.GetAsync("api/v1/Transports/schedule"))
            .Content.ReadFromJsonAsync<PagedResult<ScheduleItemModel>>();
        passengerScheduleAfterAccept!.Items.Single(s => s.Id == submittedMatch.Id).OriginAddress
            .Should().Be("Secret Driver Street 42");

        // Owner sees unlocked PII for Accepted match and masked PII for Denied match in for-offer
        var ownerMatchesAfterAccept = (await (await driverClient.GetAsync($"api/v1/Transports/for-offer/{offer.Id}"))
            .Content.ReadFromJsonAsync<PagedResult<TransportMatchModel>>())!.Items;
        var acceptedInList = ownerMatchesAfterAccept.Single(m => m.Id == submittedMatch.Id);
        acceptedInList.ContactUnlocked.Should().BeTrue();
        acceptedInList.Submitter!.Email.Should().Be(passengerEmail);
        acceptedInList.Submitter.PhoneNumber.Should().Be(passengerPhone);
        acceptedInList.Vehicle!.Number.Should().Be("999SEC");

        var deniedInList = ownerMatchesAfterAccept.Single(m => m.Id == toDeclineMatch.Id);
        deniedInList.ContactUnlocked.Should().BeFalse();
        deniedInList.Submitter!.Email.Should().BeNull();
        deniedInList.Submitter.PhoneNumber.Should().BeNull();
        deniedInList.Vehicle!.Number.Should().BeNull();

        // 6. Completed match stays unlocked
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var entity = await db.Transports.SingleAsync(t => t.Id == submittedMatch.Id);
            entity.Complete();
            await db.SaveChangesAsync();
        }

        var passengerOfferWhenCompleted = await (await passengerClient.GetAsync($"api/v1/TransportOffers/{offer.Id}"))
            .Content.ReadFromJsonAsync<TransportOfferModel>();
        passengerOfferWhenCompleted!.ContactUnlocked.Should().BeTrue();
        passengerOfferWhenCompleted.Poster!.Email.Should().Be(driverEmail);
        passengerOfferWhenCompleted.Poster.PhoneNumber.Should().Be(driverPhone);
        passengerOfferWhenCompleted.StartLocation!.Address.Should().Be("Secret Driver Street 42");
        passengerOfferWhenCompleted.Vehicle!.Number.Should().Be("999SEC");

        var ownerMatchesWhenCompleted = await (await driverClient.GetAsync($"api/v1/Transports/for-offer/{offer.Id}"))
            .Content.ReadFromJsonAsync<PagedResult<TransportMatchModel>>();
        var completedInList = ownerMatchesWhenCompleted!.Items.Single(m => m.Id == submittedMatch.Id);
        completedInList.ContactUnlocked.Should().BeTrue();
        completedInList.Submitter!.Email.Should().Be(passengerEmail);
        completedInList.Submitter.PhoneNumber.Should().Be(passengerPhone);
        completedInList.Vehicle!.Number.Should().Be("999SEC");
    }

    [Fact]
    public async Task TransportNeed_AndForNeedMatches_GateContactPiiAddressAndPlate_IncludingAfterCancel()
    {
        using var passengerClient = CreateClient();
        using var driverClient = CreateClient();
        using var bystanderClient = CreateClient();

        var passengerEmail = $"pii-need-p-{Guid.NewGuid():N}@rideshare.ee";
        var passengerPhone = "+372 5222 0001";
        var driverEmail = $"pii-need-d-{Guid.NewGuid():N}@rideshare.ee";
        var driverPhone = "+372 5222 0002";

        var passengerToken = await RegisterAsync(passengerClient, passengerEmail, passengerPhone, "Liis", "Lepp");
        var driverToken = await RegisterAsync(driverClient, driverEmail, driverPhone, "Toomas", "Kivi");
        var bystanderToken = await RegisterAsync(bystanderClient, $"pii-need-b-{Guid.NewGuid():N}@rideshare.ee", "+372 5222 0003", "Mari", "Mets");

        passengerClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", passengerToken);
        driverClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", driverToken);
        bystanderClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", bystanderToken);

        var needResp = await passengerClient.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            StartLocation = new CreateUpdateLocationModel
            {
                Country = "Estonia",
                City = "Pärnu",
                Address = "Private Pickup 7"
            },
            DestinationLocation = new CreateUpdateLocationModel
            {
                Country = "Estonia",
                City = "Tallinn",
                Address = "Private Dropoff 11"
            },
            PersonCount = 2,
            Price = 12m,
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(3)
        });
        needResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var need = await needResp.Content.ReadFromJsonAsync<TransportNeedModel>();

        // Driver submits offer on need (Status = Submitted)
        var offerResp = await driverClient.PostAsJsonAsync(
            $"api/v1/Transports/offer-for-need/{need!.Id}",
            new OfferForNeedRequest
            {
                Vehicle = new CreateUpdateVehicleModel { Make = "Volvo", Model = "V60", Number = "777DRV" },
                AvailableSeatCount = 3,
                Price = 12m
            });
        offerResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var match = await offerResp.Content.ReadFromJsonAsync<TransportMatchModel>();
        match!.ContactUnlocked.Should().BeFalse();
        match.Submitter!.Email.Should().BeNull();
        match.Submitter.PhoneNumber.Should().BeNull();
        match.Vehicle!.Number.Should().BeNull();

        // Driver cannot read passenger PII or exact address while Submitted
        var driverNeedBefore = await (await driverClient.GetAsync($"api/v1/TransportNeeds/{need.Id}"))
            .Content.ReadFromJsonAsync<TransportNeedModel>();
        driverNeedBefore!.ContactUnlocked.Should().BeFalse();
        driverNeedBefore.Poster!.ContactUnlocked.Should().BeFalse();
        driverNeedBefore.Poster.Email.Should().BeNull();
        driverNeedBefore.Poster.PhoneNumber.Should().BeNull();
        driverNeedBefore.StartLocation!.City.Should().Be("Pärnu");
        driverNeedBefore.StartLocation.Address.Should().BeNull();
        driverNeedBefore.DestinationLocation!.Address.Should().BeNull();

        var driverScheduleBefore = await (await driverClient.GetAsync("api/v1/Transports/schedule"))
            .Content.ReadFromJsonAsync<PagedResult<ScheduleItemModel>>();
        driverScheduleBefore!.Items.Single(s => s.Id == match.Id).OriginAddress.Should().BeEmpty();

        // Passenger owner viewing for-need sees driver Make/Model but NOT email, phone, or plate while Submitted
        var ownerMatchesBefore = (await (await passengerClient.GetAsync($"api/v1/Transports/for-need/{need.Id}"))
            .Content.ReadFromJsonAsync<PagedResult<TransportMatchModel>>())!.Items;
        ownerMatchesBefore.Should().ContainSingle();
        ownerMatchesBefore[0].ContactUnlocked.Should().BeFalse();
        ownerMatchesBefore[0].Submitter!.Email.Should().BeNull();
        ownerMatchesBefore[0].Submitter!.PhoneNumber.Should().BeNull();
        ownerMatchesBefore[0].Vehicle!.Make.Should().Be("Volvo");
        ownerMatchesBefore[0].Vehicle!.Model.Should().Be("V60");
        ownerMatchesBefore[0].Vehicle!.Number.Should().BeNull();

        // Accept unlocks both directions
        (await passengerClient.PostAsync($"api/v1/Transports/{match.Id}/accept", null))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        var driverNeedAccepted = await (await driverClient.GetAsync($"api/v1/TransportNeeds/{need.Id}"))
            .Content.ReadFromJsonAsync<TransportNeedModel>();
        driverNeedAccepted!.ContactUnlocked.Should().BeTrue();
        driverNeedAccepted.Poster!.Email.Should().Be(passengerEmail);
        driverNeedAccepted.Poster.PhoneNumber.Should().Be(passengerPhone);
        driverNeedAccepted.StartLocation!.Address.Should().Be("Private Pickup 7");
        driverNeedAccepted.DestinationLocation!.Address.Should().Be("Private Dropoff 11");

        var ownerMatchesAccepted = (await (await passengerClient.GetAsync($"api/v1/Transports/for-need/{need.Id}"))
            .Content.ReadFromJsonAsync<PagedResult<TransportMatchModel>>())!.Items;
        ownerMatchesAccepted[0].ContactUnlocked.Should().BeTrue();
        ownerMatchesAccepted[0].Submitter!.Email.Should().Be(driverEmail);
        ownerMatchesAccepted[0].Submitter!.PhoneNumber.Should().Be(driverPhone);
        ownerMatchesAccepted[0].Vehicle!.Number.Should().Be("777DRV");

        // Bystander still cannot read anything
        var bystanderNeed = await (await bystanderClient.GetAsync($"api/v1/TransportNeeds/{need.Id}"))
            .Content.ReadFromJsonAsync<TransportNeedModel>();
        bystanderNeed!.ContactUnlocked.Should().BeFalse();
        bystanderNeed.Poster!.Email.Should().BeNull();
        bystanderNeed.Poster.PhoneNumber.Should().BeNull();
        bystanderNeed.StartLocation!.Address.Should().BeNull();

        // Cancelling the match re-gates PII and plate number
        var cancelResp = await driverClient.PostAsync($"api/v1/Transports/{match.Id}/cancel", null);
        cancelResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var cancelledMatch = await cancelResp.Content.ReadFromJsonAsync<TransportMatchModel>();
        cancelledMatch!.Status.Should().Be("Cancelled");
        cancelledMatch.ContactUnlocked.Should().BeFalse();
        cancelledMatch.Submitter!.Email.Should().BeNull();
        cancelledMatch.Submitter.PhoneNumber.Should().BeNull();
        cancelledMatch.Vehicle!.Number.Should().BeNull();

        var driverNeedCancelled = await (await driverClient.GetAsync($"api/v1/TransportNeeds/{need.Id}"))
            .Content.ReadFromJsonAsync<TransportNeedModel>();
        driverNeedCancelled!.ContactUnlocked.Should().BeFalse();
        driverNeedCancelled.Poster!.Email.Should().BeNull();
        driverNeedCancelled.Poster.PhoneNumber.Should().BeNull();
        driverNeedCancelled.StartLocation!.Address.Should().BeNull();
        driverNeedCancelled.DestinationLocation!.Address.Should().BeNull();

        var ownerMatchesCancelled = (await (await passengerClient.GetAsync($"api/v1/Transports/for-need/{need.Id}"))
            .Content.ReadFromJsonAsync<PagedResult<TransportMatchModel>>())!.Items;
        ownerMatchesCancelled[0].ContactUnlocked.Should().BeFalse();
        ownerMatchesCancelled[0].Submitter!.Email.Should().BeNull();
        ownerMatchesCancelled[0].Submitter!.PhoneNumber.Should().BeNull();
        ownerMatchesCancelled[0].Vehicle!.Number.Should().BeNull();
    }

    [Fact]
    public async Task CounterOfferDetailEndpoint_GatesExactAddresses_UntilAcceptedOrCompleted_PreservingVehicleDetails()
    {
        using var passengerClient = CreateClient();
        using var driver1Client = CreateClient();
        using var driver2Client = CreateClient();
        using var driver3Client = CreateClient();

        var passengerToken = await RegisterAsync(passengerClient, $"cnt-off-p-{Guid.NewGuid():N}@rideshare.ee", "+372 5333 0001", "Liis", "Lepp");
        var driver1Token = await RegisterAsync(driver1Client, $"cnt-off-d1-{Guid.NewGuid():N}@rideshare.ee", "+372 5333 0002", "Toomas", "Kivi");
        var driver2Token = await RegisterAsync(driver2Client, $"cnt-off-d2-{Guid.NewGuid():N}@rideshare.ee", "+372 5333 0003", "Mart", "Kask");
        var driver3Token = await RegisterAsync(driver3Client, $"cnt-off-d3-{Guid.NewGuid():N}@rideshare.ee", "+372 5333 0004", "Jaan", "Tamm");

        passengerClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", passengerToken);
        driver1Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", driver1Token);
        driver2Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", driver2Token);
        driver3Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", driver3Token);

        var needResp = await passengerClient.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            StartLocation = new CreateUpdateLocationModel
            {
                Country = "Estonia",
                City = "Pärnu",
                Address = "Private Pickup 7"
            },
            DestinationLocation = new CreateUpdateLocationModel
            {
                Country = "Estonia",
                City = "Tallinn",
                Address = "Private Dropoff 11"
            },
            PersonCount = 1,
            Price = 12m,
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(3)
        });
        needResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var need = await needResp.Content.ReadFromJsonAsync<TransportNeedModel>();

        // Driver 1: Submitted -> Accepted -> Completed
        var match1Resp = await driver1Client.PostAsJsonAsync(
            $"api/v1/Transports/offer-for-need/{need!.Id}",
            new OfferForNeedRequest
            {
                Vehicle = new CreateUpdateVehicleModel { Make = "Volvo", Model = "V60", Color = "Blue", Number = "777DRV" },
                AvailableSeatCount = 3,
                Price = 12m
            });
        match1Resp.StatusCode.Should().Be(HttpStatusCode.Created);
        var match1 = await match1Resp.Content.ReadFromJsonAsync<TransportMatchModel>();

        // Driver 2: Submitted -> Denied
        var match2Resp = await driver2Client.PostAsJsonAsync(
            $"api/v1/Transports/offer-for-need/{need.Id}",
            new OfferForNeedRequest
            {
                Vehicle = new CreateUpdateVehicleModel { Make = "Skoda", Model = "Octavia", Number = "888DRV" },
                AvailableSeatCount = 2,
                Price = 12m
            });
        match2Resp.StatusCode.Should().Be(HttpStatusCode.Created);
        var match2 = await match2Resp.Content.ReadFromJsonAsync<TransportMatchModel>();

        // Driver 3: Submitted -> Cancelled
        var match3Resp = await driver3Client.PostAsJsonAsync(
            $"api/v1/Transports/offer-for-need/{need.Id}",
            new OfferForNeedRequest
            {
                Vehicle = new CreateUpdateVehicleModel { Make = "VW", Model = "Golf", Number = "999DRV" },
                AvailableSeatCount = 2,
                Price = 12m
            });
        match3Resp.StatusCode.Should().Be(HttpStatusCode.Created);
        var match3 = await match3Resp.Content.ReadFromJsonAsync<TransportMatchModel>();

        // 1. Submitted: 200 OK, exact addresses gated to null, own vehicle details preserved
        var submittedResp = await driver1Client.GetAsync($"api/v1/TransportOffers/{match1!.TransportOfferId}");
        submittedResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var submittedDto = await submittedResp.Content.ReadFromJsonAsync<TransportOfferModel>();
        submittedDto!.IsOwner.Should().BeTrue();
        submittedDto.IsAd.Should().BeFalse();
        submittedDto.ContactUnlocked.Should().BeFalse();
        submittedDto.StartLocation!.City.Should().Be("Pärnu");
        submittedDto.StartLocation.Address.Should().BeNull();
        submittedDto.DestinationLocation!.City.Should().Be("Tallinn");
        submittedDto.DestinationLocation.Address.Should().BeNull();
        submittedDto.Vehicle!.Make.Should().Be("Volvo");
        submittedDto.Vehicle.Model.Should().Be("V60");
        submittedDto.Vehicle.Color.Should().Be("Blue");
        submittedDto.Vehicle.Number.Should().Be("777DRV");

        // 2. Denied: exact addresses remain null, own vehicle details preserved
        (await passengerClient.PostAsync($"api/v1/Transports/{match2!.Id}/decline", null))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        var deniedResp = await driver2Client.GetAsync($"api/v1/TransportOffers/{match2.TransportOfferId}");
        deniedResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var deniedDto = await deniedResp.Content.ReadFromJsonAsync<TransportOfferModel>();
        deniedDto!.ContactUnlocked.Should().BeFalse();
        deniedDto.StartLocation!.Address.Should().BeNull();
        deniedDto.DestinationLocation!.Address.Should().BeNull();
        deniedDto.Vehicle!.Make.Should().Be("Skoda");
        deniedDto.Vehicle.Number.Should().Be("888DRV");

        // 3. Accepted then Cancelled: unlocks on accept, re-gates to null on cancel while preserving vehicle details
        (await passengerClient.PostAsync($"api/v1/Transports/{match3!.Id}/accept", null))
            .StatusCode.Should().Be(HttpStatusCode.OK);
        (await driver3Client.PostAsync($"api/v1/Transports/{match3.Id}/cancel", null))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        var cancelledResp = await driver3Client.GetAsync($"api/v1/TransportOffers/{match3.TransportOfferId}");
        cancelledResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var cancelledDto = await cancelledResp.Content.ReadFromJsonAsync<TransportOfferModel>();
        cancelledDto!.ContactUnlocked.Should().BeFalse();
        cancelledDto.StartLocation!.Address.Should().BeNull();
        cancelledDto.DestinationLocation!.Address.Should().BeNull();
        cancelledDto.Vehicle!.Make.Should().Be("VW");
        cancelledDto.Vehicle.Number.Should().Be("999DRV");

        // 4. Accepted: exact addresses unlock
        (await passengerClient.PostAsync($"api/v1/Transports/{match1.Id}/accept", null))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        var acceptedResp = await driver1Client.GetAsync($"api/v1/TransportOffers/{match1.TransportOfferId}");
        acceptedResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var acceptedDto = await acceptedResp.Content.ReadFromJsonAsync<TransportOfferModel>();
        acceptedDto!.ContactUnlocked.Should().BeTrue();
        acceptedDto.StartLocation!.Address.Should().Be("Private Pickup 7");
        acceptedDto.DestinationLocation!.Address.Should().Be("Private Dropoff 11");
        acceptedDto.Vehicle!.Number.Should().Be("777DRV");

        // 5. Completed: exact addresses stay unlocked
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var entity = await db.Transports.SingleAsync(t => t.Id == match1.Id);
            entity.Complete();
            await db.SaveChangesAsync();
        }

        var completedResp = await driver1Client.GetAsync($"api/v1/TransportOffers/{match1.TransportOfferId}");
        completedResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var completedDto = await completedResp.Content.ReadFromJsonAsync<TransportOfferModel>();
        completedDto!.ContactUnlocked.Should().BeTrue();
        completedDto.StartLocation!.Address.Should().Be("Private Pickup 7");
        completedDto.DestinationLocation!.Address.Should().Be("Private Dropoff 11");
        completedDto.Vehicle!.Number.Should().Be("777DRV");
    }

    [Fact]
    public async Task CounterNeedDetailEndpoint_GatesExactAddresses_UntilAcceptedOrCompleted()
    {
        using var driverClient = CreateClient();
        using var passenger1Client = CreateClient();
        using var passenger2Client = CreateClient();
        using var passenger3Client = CreateClient();

        var driverToken = await RegisterAsync(driverClient, $"cnt-need-d-{Guid.NewGuid():N}@rideshare.ee", "+372 5444 0001", "Jaan", "Tamm");
        var p1Token = await RegisterAsync(passenger1Client, $"cnt-need-p1-{Guid.NewGuid():N}@rideshare.ee", "+372 5444 0002", "Kati", "Kask");
        var p2Token = await RegisterAsync(passenger2Client, $"cnt-need-p2-{Guid.NewGuid():N}@rideshare.ee", "+372 5444 0003", "Mati", "Mets");
        var p3Token = await RegisterAsync(passenger3Client, $"cnt-need-p3-{Guid.NewGuid():N}@rideshare.ee", "+372 5444 0004", "Mari", "Lepp");

        driverClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", driverToken);
        passenger1Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", p1Token);
        passenger2Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", p2Token);
        passenger3Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", p3Token);

        var offerResp = await driverClient.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel
            {
                Country = "Estonia",
                Province = "Harjumaa",
                City = "Tallinn",
                Address = "Secret Driver Street 42"
            },
            DestinationLocation = new CreateUpdateLocationModel
            {
                Country = "Estonia",
                Province = "Tartumaa",
                City = "Tartu",
                Address = "Secret Dropoff Alley 9"
            },
            Vehicle = new CreateUpdateVehicleModel
            {
                Make = "Skoda",
                Model = "Octavia",
                Number = "999SEC"
            },
            AvailableSeatCount = 4,
            Price = 15m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(3)
        });
        offerResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var offer = await offerResp.Content.ReadFromJsonAsync<TransportOfferModel>();

        // Passenger 1: Submitted -> Accepted -> Completed
        var match1Resp = await passenger1Client.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{offer!.Id}",
            new RequestForOfferRequest { PersonCount = 1, Price = 15m });
        match1Resp.StatusCode.Should().Be(HttpStatusCode.Created);
        var match1 = await match1Resp.Content.ReadFromJsonAsync<TransportMatchModel>();

        // Passenger 2: Submitted -> Denied
        var match2Resp = await passenger2Client.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{offer.Id}",
            new RequestForOfferRequest { PersonCount = 1, Price = 15m });
        match2Resp.StatusCode.Should().Be(HttpStatusCode.Created);
        var match2 = await match2Resp.Content.ReadFromJsonAsync<TransportMatchModel>();

        // Passenger 3: Submitted -> Accepted -> Cancelled (verifies re-gating on cancellation)
        var match3Resp = await passenger3Client.PostAsJsonAsync(
            $"api/v1/Transports/request-for-offer/{offer.Id}",
            new RequestForOfferRequest { PersonCount = 1, Price = 15m });
        match3Resp.StatusCode.Should().Be(HttpStatusCode.Created);
        var match3 = await match3Resp.Content.ReadFromJsonAsync<TransportMatchModel>();

        // 1. Submitted: 200 OK, exact addresses gated to null
        var submittedResp = await passenger1Client.GetAsync($"api/v1/TransportNeeds/{match1!.TransportNeedId}");
        submittedResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var submittedDto = await submittedResp.Content.ReadFromJsonAsync<TransportNeedModel>();
        submittedDto!.IsOwner.Should().BeTrue();
        submittedDto.IsAd.Should().BeFalse();
        submittedDto.ContactUnlocked.Should().BeFalse();
        submittedDto.StartLocation!.City.Should().Be("Tallinn");
        submittedDto.StartLocation.Address.Should().BeNull();
        submittedDto.DestinationLocation!.City.Should().Be("Tartu");
        submittedDto.DestinationLocation.Address.Should().BeNull();

        // 2. Denied: exact addresses remain null
        (await driverClient.PostAsync($"api/v1/Transports/{match2!.Id}/decline", null))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        var deniedResp = await passenger2Client.GetAsync($"api/v1/TransportNeeds/{match2.TransportNeedId}");
        deniedResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var deniedDto = await deniedResp.Content.ReadFromJsonAsync<TransportNeedModel>();
        deniedDto!.ContactUnlocked.Should().BeFalse();
        deniedDto.StartLocation!.Address.Should().BeNull();
        deniedDto.DestinationLocation!.Address.Should().BeNull();

        // 3. Accepted then Cancelled: unlocks on accept, re-gates to null on cancel
        (await driverClient.PostAsync($"api/v1/Transports/{match3!.Id}/accept", null))
            .StatusCode.Should().Be(HttpStatusCode.OK);
        (await passenger3Client.PostAsync($"api/v1/Transports/{match3.Id}/cancel", null))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        var cancelledResp = await passenger3Client.GetAsync($"api/v1/TransportNeeds/{match3.TransportNeedId}");
        cancelledResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var cancelledDto = await cancelledResp.Content.ReadFromJsonAsync<TransportNeedModel>();
        cancelledDto!.ContactUnlocked.Should().BeFalse();
        cancelledDto.StartLocation!.Address.Should().BeNull();
        cancelledDto.DestinationLocation!.Address.Should().BeNull();

        // 4. Accepted: exact addresses unlock
        (await driverClient.PostAsync($"api/v1/Transports/{match1.Id}/accept", null))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        var acceptedResp = await passenger1Client.GetAsync($"api/v1/TransportNeeds/{match1.TransportNeedId}");
        acceptedResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var acceptedDto = await acceptedResp.Content.ReadFromJsonAsync<TransportNeedModel>();
        acceptedDto!.ContactUnlocked.Should().BeTrue();
        acceptedDto.StartLocation!.Address.Should().Be("Secret Driver Street 42");
        acceptedDto.DestinationLocation!.Address.Should().Be("Secret Dropoff Alley 9");

        // 5. Completed: exact addresses stay unlocked
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var entity = await db.Transports.SingleAsync(t => t.Id == match1.Id);
            entity.Complete();
            await db.SaveChangesAsync();
        }

        var completedResp = await passenger1Client.GetAsync($"api/v1/TransportNeeds/{match1.TransportNeedId}");
        completedResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var completedDto = await completedResp.Content.ReadFromJsonAsync<TransportNeedModel>();
        completedDto!.ContactUnlocked.Should().BeTrue();
        completedDto.StartLocation!.Address.Should().Be("Secret Driver Street 42");
        completedDto.DestinationLocation!.Address.Should().Be("Secret Dropoff Alley 9");
    }

    [Fact]
    public async Task LinkedOfferMatch_UnlocksDriverPiiPaymentInstructionsAndBlockExemption_ForAcceptedAndCompletedPassenger()
    {
        using var driverClient = CreateClient();
        using var passengerClient = CreateClient();
        using var bystanderClient = CreateClient();
        using var anonymousClient = CreateClient();

        var driverEmail = $"pii-lnk-drv-{Guid.NewGuid():N}@rideshare.ee";
        var driverPhone = "+372 5555 0001";
        var passengerEmail = $"pii-lnk-pax-{Guid.NewGuid():N}@rideshare.ee";
        var passengerPhone = "+372 5555 0002";

        var driverToken = await RegisterAsync(driverClient, driverEmail, driverPhone, "Jaan", "Tamm");
        var passengerToken = await RegisterAsync(passengerClient, passengerEmail, passengerPhone, "Kati", "Kask");
        var bystanderToken = await RegisterAsync(bystanderClient, $"pii-lnk-bys-{Guid.NewGuid():N}@rideshare.ee", "+372 5555 0003", "Peeter", "Paju");

        driverClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", driverToken);
        passengerClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", passengerToken);
        bystanderClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", bystanderToken);

        // Driver posts an active offer with stop, plate number, and payment instructions
        var offerResp = await driverClient.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel
            {
                Country = "Estonia",
                Province = "Harjumaa",
                City = "Tallinn",
                Address = "Secret Linked Start 10"
            },
            DestinationLocation = new CreateUpdateLocationModel
            {
                Country = "Estonia",
                Province = "Tartumaa",
                City = "Tartu",
                Address = "Secret Linked Dest 20"
            },
            StopLocations =
            [
                new StopLocationModel
                {
                    OrderIndex = 0,
                    City = "Paide",
                    Address = "Secret Stop Station 5",
                    EstimatedOffsetMinutes = 60,
                    PriceFromStart = 8m
                }
            ],
            Vehicle = new CreateUpdateVehicleModel
            {
                Make = "Skoda",
                Model = "Superb",
                Number = "523LNK"
            },
            AvailableSeatCount = 3,
            Price = 15m,
            AcceptedPaymentMethods = ["Cash", "BankTransfer"],
            PaymentInstructions = "IBAN EE1234567890",
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(3)
        });
        offerResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var offer = await offerResp.Content.ReadFromJsonAsync<TransportOfferModel>();

        // Passenger posts a transport need
        var needResp = await passengerClient.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            StartLocation = new CreateUpdateLocationModel
            {
                Country = "Estonia",
                City = "Tallinn",
                Address = "Passenger Home 1"
            },
            DestinationLocation = new CreateUpdateLocationModel
            {
                Country = "Estonia",
                City = "Tartu",
                Address = "Passenger Work 2"
            },
            PersonCount = 1,
            Price = 15m,
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(3)
        });
        needResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var need = await needResp.Content.ReadFromJsonAsync<TransportNeedModel>();

        // Driver links their existing offer to the passenger's need (Status = Submitted)
        var linkResp = await driverClient.PostAsJsonAsync(
            $"api/v1/Transports/offer-for-need/{need!.Id}",
            new OfferForNeedRequest { ExistingOfferId = offer!.Id });
        linkResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var match = await linkResp.Content.ReadFromJsonAsync<TransportMatchModel>();

        // 1. Before acceptance: passenger, bystander, and anonymous callers all receive masked fields
        foreach (var client in new[] { passengerClient, bystanderClient, anonymousClient })
        {
            var resp = await client.GetAsync($"api/v1/TransportOffers/{offer.Id}");
            resp.StatusCode.Should().Be(HttpStatusCode.OK);
            var dto = await resp.Content.ReadFromJsonAsync<TransportOfferModel>();
            dto!.ContactUnlocked.Should().BeFalse();
            dto.Poster!.ContactUnlocked.Should().BeFalse();
            dto.Poster.Email.Should().BeNull();
            dto.Poster.PhoneNumber.Should().BeNull();
            dto.StartLocation!.Address.Should().BeNull();
            dto.DestinationLocation!.Address.Should().BeNull();
            dto.StopLocations.Should().ContainSingle();
            dto.StopLocations![0].Address.Should().BeNull();
            dto.Vehicle!.Number.Should().BeNull();
            dto.PaymentInstructions.Should().BeNull();
        }

        // 2. Passenger accepts the linked offer -> unlocks driver PII, addresses, stop address, plate, and payment instructions
        (await passengerClient.PostAsync($"api/v1/Transports/{match!.Id}/accept", null))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        var acceptedOfferResp = await passengerClient.GetAsync($"api/v1/TransportOffers/{offer.Id}");
        acceptedOfferResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var acceptedOffer = await acceptedOfferResp.Content.ReadFromJsonAsync<TransportOfferModel>();
        acceptedOffer!.ContactUnlocked.Should().BeTrue();
        acceptedOffer.Poster!.ContactUnlocked.Should().BeTrue();
        acceptedOffer.Poster.Email.Should().Be(driverEmail);
        acceptedOffer.Poster.PhoneNumber.Should().Be(driverPhone);
        acceptedOffer.StartLocation!.Address.Should().Be("Secret Linked Start 10");
        acceptedOffer.DestinationLocation!.Address.Should().Be("Secret Linked Dest 20");
        acceptedOffer.StopLocations.Should().ContainSingle();
        acceptedOffer.StopLocations![0].Address.Should().Be("Secret Stop Station 5");
        acceptedOffer.Vehicle!.Number.Should().Be("523LNK");
        acceptedOffer.PaymentInstructions.Should().Be("IBAN EE1234567890");

        // Bystander and anonymous callers still receive masked fields after passenger accepts
        foreach (var client in new[] { bystanderClient, anonymousClient })
        {
            var resp = await client.GetAsync($"api/v1/TransportOffers/{offer.Id}");
            resp.StatusCode.Should().Be(HttpStatusCode.OK);
            var dto = await resp.Content.ReadFromJsonAsync<TransportOfferModel>();
            dto!.ContactUnlocked.Should().BeFalse();
            dto.Poster!.Email.Should().BeNull();
            dto.Poster.PhoneNumber.Should().BeNull();
            dto.StartLocation!.Address.Should().BeNull();
            dto.DestinationLocation!.Address.Should().BeNull();
            dto.StopLocations![0].Address.Should().BeNull();
            dto.Vehicle!.Number.Should().BeNull();
            dto.PaymentInstructions.Should().BeNull();
        }

        // 3. Bilateral UserBlock: driver blocks passenger and bystander
        // Accepted passenger retains access (ContactUnlocked exemption), while blocked bystander gets 404
        (await driverClient.PostAsJsonAsync("api/v1/Account/Blocks", new CreateUserBlockRequest { BlockedUserId = need.UserId }))
            .StatusCode.Should().Be(HttpStatusCode.Created);

        var blockedPassengerResp = await passengerClient.GetAsync($"api/v1/TransportOffers/{offer.Id}");
        blockedPassengerResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var blockedPassengerOffer = await blockedPassengerResp.Content.ReadFromJsonAsync<TransportOfferModel>();
        blockedPassengerOffer!.ContactUnlocked.Should().BeTrue();
        blockedPassengerOffer.Poster!.Email.Should().Be(driverEmail);
        blockedPassengerOffer.Poster.PhoneNumber.Should().Be(driverPhone);
        blockedPassengerOffer.StartLocation!.Address.Should().Be("Secret Linked Start 10");
        blockedPassengerOffer.DestinationLocation!.Address.Should().Be("Secret Linked Dest 20");
        blockedPassengerOffer.StopLocations![0].Address.Should().Be("Secret Stop Station 5");
        blockedPassengerOffer.Vehicle!.Number.Should().Be("523LNK");
        blockedPassengerOffer.PaymentInstructions.Should().Be("IBAN EE1234567890");

        // Bystander blocks driver -> non-accepted blocked caller gets 404 NotFound
        (await bystanderClient.PostAsJsonAsync("api/v1/Account/Blocks", new CreateUserBlockRequest { BlockedUserId = offer.UserId }))
            .StatusCode.Should().Be(HttpStatusCode.Created);
        (await bystanderClient.GetAsync($"api/v1/TransportOffers/{offer.Id}"))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);

        // 4. Completed match stays unlocked even with UserBlock in place
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var entity = await db.Transports.SingleAsync(t => t.Id == match.Id);
            entity.Complete();
            await db.SaveChangesAsync();
        }

        var completedOfferResp = await passengerClient.GetAsync($"api/v1/TransportOffers/{offer.Id}");
        completedOfferResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var completedOffer = await completedOfferResp.Content.ReadFromJsonAsync<TransportOfferModel>();
        completedOffer!.ContactUnlocked.Should().BeTrue();
        completedOffer.Poster!.Email.Should().Be(driverEmail);
        completedOffer.Poster.PhoneNumber.Should().Be(driverPhone);
        completedOffer.StartLocation!.Address.Should().Be("Secret Linked Start 10");
        completedOffer.DestinationLocation!.Address.Should().Be("Secret Linked Dest 20");
        completedOffer.StopLocations![0].Address.Should().Be("Secret Stop Station 5");
        completedOffer.Vehicle!.Number.Should().Be("523LNK");
        completedOffer.PaymentInstructions.Should().Be("IBAN EE1234567890");
    }
}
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
            entity.Status = ETransportStatus.Completed;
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
}
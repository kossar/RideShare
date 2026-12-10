using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using RideShare.Application.DTOs.Identity;
using RideShare.Application.DTOs.Location;
using RideShare.Application.DTOs.Transport;
using RideShare.Application.DTOs.TransportNeed;
using RideShare.Application.DTOs.Vehicle;
using RideShare.IntegrationTests.Factories;
using Xunit;

namespace RideShare.IntegrationTests.Tests;

public class RideChatIntegrationTests : IClassFixture<RideShareWebApplicationFactory>
{
    private readonly RideShareWebApplicationFactory _factory;

    public RideChatIntegrationTests(RideShareWebApplicationFactory factory)
    {
        _factory = factory;
    }

    private HttpClient CreateClient() =>
        _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    private static async Task<string> RegisterAsync(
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
            Firstname = firstName,
            Lastname = lastName,
            PhoneNumber = phone
        });
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        var jwt = await resp.Content.ReadFromJsonAsync<JwtResponse>();
        return jwt!.Token;
    }

    private async Task<(HttpClient Passenger, HttpClient Driver, HttpClient Bystander, Guid NeedId, Guid MatchId)>
        CreateMatchedRideAsync()
    {
        var passenger = CreateClient();
        var driver = CreateClient();
        var bystander = CreateClient();

        var passengerToken = await RegisterAsync(passenger, $"cp-{Guid.NewGuid():N}@rideshare.ee", "+372 5200 0001", "Mari", "Mets");
        var driverToken = await RegisterAsync(driver, $"cd-{Guid.NewGuid():N}@rideshare.ee", "+372 5200 0002", "Kalle", "Kivi");
        var bystanderToken = await RegisterAsync(bystander, $"cb-{Guid.NewGuid():N}@rideshare.ee", "+372 5200 0003", "Toomas", "Tamm");

        passenger.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", passengerToken);
        driver.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", driverToken);
        bystander.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", bystanderToken);

        var needResp = await passenger.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Raekoja 1" },
            PersonCount = 1,
            Price = 12m,
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(3)
        });
        needResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var need = await needResp.Content.ReadFromJsonAsync<TransportNeedModel>();

        var offerResp = await driver.PostAsJsonAsync($"api/v1/Transports/offer-for-need/{need!.Id}", new OfferForNeedRequest
        {
            Vehicle = new CreateUpdateVehicleModel { Make = "Toyota", Model = "Corolla", Number = "789XYZ" },
            AvailableSeatCount = 3,
            Price = 12m,
            Description = "Saab kaasa"
        });
        offerResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var match = await offerResp.Content.ReadFromJsonAsync<TransportMatchModel>();

        return (passenger, driver, bystander, need.Id, match!.Id);
    }

    [Fact]
    public async Task ChatMessages_ParticipantsCanExchange_UnreadTrackingAndIdorEnforced()
    {
        var (passenger, driver, bystander, needId, matchId) = await CreateMatchedRideAsync();
        using var _p = passenger;
        using var _d = driver;
        using var _b = bystander;
        using var anon = CreateClient();

        // Unauthenticated gets 401
        (await anon.GetAsync($"api/v1/Transports/{matchId}/messages")).StatusCode
            .Should().Be(HttpStatusCode.Unauthorized);
        (await anon.PostAsync($"api/v1/Transports/{matchId}/messages/read", null)).StatusCode
            .Should().Be(HttpStatusCode.Unauthorized);
        (await anon.PostAsJsonAsync($"api/v1/Transports/{matchId}/messages", new SendChatMessageRequest { Content = "Hi" }))
            .StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // Unknown transport ID gets 404
        var unknownId = Guid.NewGuid();
        (await passenger.GetAsync($"api/v1/Transports/{unknownId}/messages")).StatusCode
            .Should().Be(HttpStatusCode.NotFound);
        (await passenger.PostAsync($"api/v1/Transports/{unknownId}/messages/read", null)).StatusCode
            .Should().Be(HttpStatusCode.NotFound);
        (await passenger.PostAsJsonAsync($"api/v1/Transports/{unknownId}/messages", new SendChatMessageRequest { Content = "Hi" }))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);

        // Bystander (authenticated non-participant) gets 403 Forbidden on GET, read-receipt POST, and send POST
        (await bystander.GetAsync($"api/v1/Transports/{matchId}/messages")).StatusCode
            .Should().Be(HttpStatusCode.Forbidden);
        (await bystander.PostAsync($"api/v1/Transports/{matchId}/messages/read", null)).StatusCode
            .Should().Be(HttpStatusCode.Forbidden);
        (await bystander.PostAsJsonAsync($"api/v1/Transports/{matchId}/messages", new SendChatMessageRequest { Content = "Snooping" }))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // Driver sends message (including control char & HTML snippet stored safely as plain text)
        var sendResp = await driver.PostAsJsonAsync($"api/v1/Transports/{matchId}/messages", new SendChatMessageRequest
        {
            Content = "  Tere! <script>alert(1)</script>\u0007\nKohtume Viru ees?  "
        });
        sendResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var sentMsg = await sendResp.Content.ReadFromJsonAsync<ChatMessageModel>();
        sentMsg.Should().NotBeNull();
        sentMsg!.TransportId.Should().Be(matchId);
        sentMsg.SenderName.Should().Be("Kalle Kivi");
        sentMsg.IsOwnMessage.Should().BeTrue();
        sentMsg.Content.Should().Be("Tere! <script>alert(1)</script>\nKohtume Viru ees?");

        // Passenger sees UnreadMessageCount == 1 on matches list and schedule
        var ownerMatches = await (await passenger.GetAsync($"api/v1/Transports/for-need/{needId}"))
            .Content.ReadFromJsonAsync<List<TransportMatchModel>>();
        ownerMatches.Should().ContainSingle(m => m.Id == matchId && m.UnreadMessageCount == 1);

        var passengerSchedule = await (await passenger.GetAsync("api/v1/Transports/schedule"))
            .Content.ReadFromJsonAsync<List<ScheduleItemModel>>();
        passengerSchedule.Should().ContainSingle(s => s.Id == matchId && s.UnreadMessageCount == 1);

        // Driver sees UnreadMessageCount == 0 for own message
        var driverMatches = await (await driver.GetAsync($"api/v1/Transports/for-need/{needId}"))
            .Content.ReadFromJsonAsync<List<TransportMatchModel>>();
        driverMatches.Should().ContainSingle(m => m.Id == matchId && m.UnreadMessageCount == 0);

        // Passenger fetches chat (GET) -> receives message with IsOwnMessage == false and ReadAt == null (GET is read-only)
        var passengerMsgsResp = await passenger.GetAsync($"api/v1/Transports/{matchId}/messages");
        passengerMsgsResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var passengerMsgs = await passengerMsgsResp.Content.ReadFromJsonAsync<List<ChatMessageModel>>();
        passengerMsgs.Should().ContainSingle();
        passengerMsgs![0].IsOwnMessage.Should().BeFalse();
        passengerMsgs[0].ReadAt.Should().BeNull();

        // Passenger's unread count is STILL 1 after GET
        var ownerMatchesAfterGet = await (await passenger.GetAsync($"api/v1/Transports/for-need/{needId}"))
            .Content.ReadFromJsonAsync<List<TransportMatchModel>>();
        ownerMatchesAfterGet.Should().ContainSingle(m => m.Id == matchId && m.UnreadMessageCount == 1);

        // Passenger explicitly marks messages as read via POST /messages/read
        var markReadResp = await passenger.PostAsync($"api/v1/Transports/{matchId}/messages/read", null);
        markReadResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var markReadBody = await markReadResp.Content.ReadFromJsonAsync<MarkChatMessagesReadResponse>();
        markReadBody.Should().NotBeNull();
        markReadBody!.MarkedCount.Should().Be(1);

        // Repeating POST /messages/read is idempotent (MarkedCount == 0)
        var secondMarkReadResp = await passenger.PostAsync($"api/v1/Transports/{matchId}/messages/read", null);
        secondMarkReadResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var secondMarkReadBody = await secondMarkReadResp.Content.ReadFromJsonAsync<MarkChatMessagesReadResponse>();
        secondMarkReadBody!.MarkedCount.Should().Be(0);

        // Passenger's GET now shows ReadAt populated and unread count is 0
        var passengerMsgsAfterRead = await (await passenger.GetAsync($"api/v1/Transports/{matchId}/messages"))
            .Content.ReadFromJsonAsync<List<ChatMessageModel>>();
        passengerMsgsAfterRead.Should().ContainSingle();
        passengerMsgsAfterRead![0].ReadAt.Should().NotBeNull();

        var ownerMatchesAfterRead = await (await passenger.GetAsync($"api/v1/Transports/for-need/{needId}"))
            .Content.ReadFromJsonAsync<List<TransportMatchModel>>();
        ownerMatchesAfterRead.Should().ContainSingle(m => m.Id == matchId && m.UnreadMessageCount == 0);

        // Passenger replies -> driver reads both messages in chronological order
        var replyResp = await passenger.PostAsJsonAsync($"api/v1/Transports/{matchId}/messages", new SendChatMessageRequest
        {
            Content = "Sobib, olen kell 9 kohal!"
        });
        replyResp.StatusCode.Should().Be(HttpStatusCode.Created);

        var driverMsgs = await (await driver.GetAsync($"api/v1/Transports/{matchId}/messages"))
            .Content.ReadFromJsonAsync<List<ChatMessageModel>>();
        driverMsgs.Should().HaveCount(2);
        driverMsgs![0].IsOwnMessage.Should().BeTrue();
        driverMsgs[1].IsOwnMessage.Should().BeFalse();
        driverMsgs[1].Content.Should().Be("Sobib, olen kell 9 kohal!");
    }

    [Fact]
    public async Task ChatMessages_ValidationAndCancelledMatchBehavior()
    {
        var (passenger, driver, bystander, _, matchId) = await CreateMatchedRideAsync();
        using var _p = passenger;
        using var _d = driver;
        using var _b = bystander;

        // Empty / whitespace / over-length rejected with 400
        (await passenger.PostAsJsonAsync($"api/v1/Transports/{matchId}/messages", new SendChatMessageRequest { Content = "   " }))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await passenger.PostAsJsonAsync($"api/v1/Transports/{matchId}/messages", new SendChatMessageRequest { Content = new string('x', 1001) }))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Send one message before cancelling
        (await driver.PostAsJsonAsync($"api/v1/Transports/{matchId}/messages", new SendChatMessageRequest { Content = "Before cancel" }))
            .StatusCode.Should().Be(HttpStatusCode.Created);

        // Cancel match
        (await driver.PostAsync($"api/v1/Transports/{matchId}/cancel", null)).StatusCode
            .Should().Be(HttpStatusCode.OK);

        // Participants can still read history (200), but cannot send new messages (409)
        var historyResp = await passenger.GetAsync($"api/v1/Transports/{matchId}/messages");
        historyResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var history = await historyResp.Content.ReadFromJsonAsync<List<ChatMessageModel>>();
        history.Should().ContainSingle(m => m.Content == "Before cancel");

        (await passenger.PostAsJsonAsync($"api/v1/Transports/{matchId}/messages", new SendChatMessageRequest { Content = "After cancel" }))
            .StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task ChatMessages_DeniedMatchRejectsNewMessagesWithConflict()
    {
        var (passenger, driver, bystander, _, matchId) = await CreateMatchedRideAsync();
        using var _p = passenger;
        using var _d = driver;
        using var _b = bystander;

        (await passenger.PostAsync($"api/v1/Transports/{matchId}/decline", null)).StatusCode
            .Should().Be(HttpStatusCode.OK);

        (await driver.GetAsync($"api/v1/Transports/{matchId}/messages")).StatusCode
            .Should().Be(HttpStatusCode.OK);
        (await driver.PostAsJsonAsync($"api/v1/Transports/{matchId}/messages", new SendChatMessageRequest { Content = "After decline" }))
            .StatusCode.Should().Be(HttpStatusCode.Conflict);
    }
}
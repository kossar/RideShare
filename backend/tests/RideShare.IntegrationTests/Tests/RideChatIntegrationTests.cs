using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Identity;
using RideShare.Application.DTOs.Location;
using RideShare.Application.DTOs.Notification;
using RideShare.Application.DTOs.Transport;
using RideShare.Application.DTOs.TransportNeed;
using RideShare.Application.DTOs.TransportOffer;
using RideShare.Application.DTOs.Vehicle;
using RideShare.Domain.Entities;
using RideShare.Infrastructure.Persistence;
using RideShare.IntegrationTests.Factories;
using RideShare.IntegrationTests.Helpers;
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
            .Content.ReadFromJsonAsync<RideShare.Application.DTOs.Common.PagedResult<TransportMatchModel>>();
        ownerMatches!.Items.Should().ContainSingle(m => m.Id == matchId && m.UnreadMessageCount == 1);

        var passengerSchedule = await (await passenger.GetAsync("api/v1/Transports/schedule"))
            .Content.ReadFromJsonAsync<RideShare.Application.DTOs.Common.PagedResult<ScheduleItemModel>>();
        passengerSchedule!.Items.Should().ContainSingle(s => s.Id == matchId && s.UnreadMessageCount == 1);

        // Driver sees UnreadMessageCount == 0 for own message
        var driverMatches = await (await driver.GetAsync($"api/v1/Transports/for-need/{needId}"))
            .Content.ReadFromJsonAsync<RideShare.Application.DTOs.Common.PagedResult<TransportMatchModel>>();
        driverMatches!.Items.Should().ContainSingle(m => m.Id == matchId && m.UnreadMessageCount == 0);

        // Passenger fetches chat (GET) -> receives message with IsOwnMessage == false and ReadAt == null (GET is read-only)
        var passengerMsgsResp = await passenger.GetAsync($"api/v1/Transports/{matchId}/messages");
        passengerMsgsResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var passengerMsgs = await passengerMsgsResp.Content.ReadFromJsonAsync<ChatMessagesResponse>();
        passengerMsgs!.Items.Should().ContainSingle();
        passengerMsgs.HasMore.Should().BeFalse();
        passengerMsgs.Items[0].IsOwnMessage.Should().BeFalse();
        passengerMsgs.Items[0].ReadAt.Should().BeNull();

        // Passenger's unread count is STILL 1 after GET
        var ownerMatchesAfterGet = await (await passenger.GetAsync($"api/v1/Transports/for-need/{needId}"))
            .Content.ReadFromJsonAsync<RideShare.Application.DTOs.Common.PagedResult<TransportMatchModel>>();
        ownerMatchesAfterGet!.Items.Should().ContainSingle(m => m.Id == matchId && m.UnreadMessageCount == 1);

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
            .Content.ReadFromJsonAsync<ChatMessagesResponse>();
        passengerMsgsAfterRead!.Items.Should().ContainSingle();
        passengerMsgsAfterRead.Items[0].ReadAt.Should().NotBeNull();

        var ownerMatchesAfterRead = await (await passenger.GetAsync($"api/v1/Transports/for-need/{needId}"))
            .Content.ReadFromJsonAsync<RideShare.Application.DTOs.Common.PagedResult<TransportMatchModel>>();
        ownerMatchesAfterRead!.Items.Should().ContainSingle(m => m.Id == matchId && m.UnreadMessageCount == 0);

        // Passenger replies -> driver reads both messages in chronological order
        var replyResp = await passenger.PostAsJsonAsync($"api/v1/Transports/{matchId}/messages", new SendChatMessageRequest
        {
            Content = "Sobib, olen kell 9 kohal!"
        });
        replyResp.StatusCode.Should().Be(HttpStatusCode.Created);

        var driverMsgs = await (await driver.GetAsync($"api/v1/Transports/{matchId}/messages"))
            .Content.ReadFromJsonAsync<ChatMessagesResponse>();
        driverMsgs!.Items.Should().HaveCount(2);
        driverMsgs.Items[0].IsOwnMessage.Should().BeTrue();
        driverMsgs.Items[1].IsOwnMessage.Should().BeFalse();
        driverMsgs.Items[1].Content.Should().Be("Sobib, olen kell 9 kohal!");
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
        var history = await historyResp.Content.ReadFromJsonAsync<ChatMessagesResponse>();
        history!.Items.Should().ContainSingle(m => m.Content == "Before cancel");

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

    [Fact]
    public async Task ChatMessages_CursorPagination_SupportsBeforeAfterHasMoreAndValidation()
    {
        var (passenger, driver, bystander, _, matchId) = await CreateMatchedRideAsync();
        using var _p = passenger;
        using var _d = driver;
        using var _b = bystander;

        var sentIds = new List<Guid>(5);
        for (var i = 1; i <= 5; i++)
        {
            var sender = i % 2 == 1 ? driver : passenger;
            var resp = await sender.PostAsJsonAsync($"api/v1/Transports/{matchId}/messages", new SendChatMessageRequest
            {
                Content = $"Msg-{i}"
            });
            resp.StatusCode.Should().Be(HttpStatusCode.Created);
            var msg = await resp.Content.ReadFromJsonAsync<ChatMessageModel>();
            sentIds.Add(msg!.Id);
            await Task.Delay(15);
        }

        // Initial page (latest 2): Msg-4, Msg-5 with HasMore=true
        var latestPage = await (await passenger.GetAsync($"api/v1/Transports/{matchId}/messages?limit=2"))
            .Content.ReadFromJsonAsync<ChatMessagesResponse>();
        latestPage.Should().NotBeNull();
        latestPage!.HasMore.Should().BeTrue();
        latestPage.Items.Select(m => m.Content).Should().Equal("Msg-4", "Msg-5");
        latestPage.OldestMessageId.Should().Be(sentIds[3]);
        latestPage.NewestMessageId.Should().Be(sentIds[4]);

        // Scroll back (before=Msg-4, limit=2): Msg-2, Msg-3 with HasMore=true
        var beforePage1 = await (await passenger.GetAsync(
                $"api/v1/Transports/{matchId}/messages?limit=2&before={latestPage.OldestMessageId}"))
            .Content.ReadFromJsonAsync<ChatMessagesResponse>();
        beforePage1!.HasMore.Should().BeTrue();
        beforePage1.Items.Select(m => m.Content).Should().Equal("Msg-2", "Msg-3");

        // Scroll back again (before=Msg-2, limit=2): Msg-1 with HasMore=false
        var beforePage2 = await (await passenger.GetAsync(
                $"api/v1/Transports/{matchId}/messages?limit=2&before={beforePage1.OldestMessageId}"))
            .Content.ReadFromJsonAsync<ChatMessagesResponse>();
        beforePage2!.HasMore.Should().BeFalse();
        beforePage2.Items.Select(m => m.Content).Should().Equal("Msg-1");

        // Delta sync forward (after=Msg-2, limit=2): Msg-3, Msg-4 with HasMore=true
        var afterPage1 = await (await passenger.GetAsync(
                $"api/v1/Transports/{matchId}/messages?limit=2&after={sentIds[1]}"))
            .Content.ReadFromJsonAsync<ChatMessagesResponse>();
        afterPage1!.HasMore.Should().BeTrue();
        afterPage1.Items.Select(m => m.Content).Should().Equal("Msg-3", "Msg-4");

        // Delta sync remaining (after=Msg-4, limit=2): Msg-5 with HasMore=false
        var afterPage2 = await (await passenger.GetAsync(
                $"api/v1/Transports/{matchId}/messages?limit=2&after={afterPage1.NewestMessageId}"))
            .Content.ReadFromJsonAsync<ChatMessagesResponse>();
        afterPage2!.HasMore.Should().BeFalse();
        afterPage2.Items.Select(m => m.Content).Should().Equal("Msg-5");

        // Delta sync at tip (after=Msg-5): empty items, HasMore=false
        var afterTip = await (await passenger.GetAsync(
                $"api/v1/Transports/{matchId}/messages?after={sentIds[4]}"))
            .Content.ReadFromJsonAsync<ChatMessagesResponse>();
        afterTip!.HasMore.Should().BeFalse();
        afterTip.Items.Should().BeEmpty();
        afterTip.OldestMessageId.Should().BeNull();
        afterTip.NewestMessageId.Should().BeNull();

        // Validation: both before and after -> 400; empty guid -> 400; unknown cursor -> 400
        (await passenger.GetAsync($"api/v1/Transports/{matchId}/messages?before={sentIds[3]}&after={sentIds[0]}"))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await passenger.GetAsync($"api/v1/Transports/{matchId}/messages?before={Guid.Empty}"))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await passenger.GetAsync($"api/v1/Transports/{matchId}/messages?before={Guid.NewGuid()}"))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await passenger.GetAsync($"api/v1/Transports/{matchId}/messages?after={Guid.NewGuid()}"))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Non-participant still receives 403 even with invalid cursor
        (await bystander.GetAsync($"api/v1/Transports/{matchId}/messages?before={Guid.NewGuid()}"))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task ChatMessages_CursorPagination_TieBreaksIdenticalTimestampsWithoutSkipsOrDuplicates()
    {
        var (passenger, driver, bystander, _, matchId) = await CreateMatchedRideAsync();
        using var _p = passenger;
        using var _d = driver;
        using var _b = bystander;

        var firstResp = await driver.PostAsJsonAsync($"api/v1/Transports/{matchId}/messages", new SendChatMessageRequest
        {
            Content = "Tie-A"
        });
        firstResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var firstMsg = (await firstResp.Content.ReadFromJsonAsync<ChatMessageModel>())!;

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var msgB = new ChatMessage { TransportId = matchId, SenderId = firstMsg.SenderId, Content = "Tie-B" };
            var msgC = new ChatMessage { TransportId = matchId, SenderId = firstMsg.SenderId, Content = "Tie-C" };
            db.ChatMessages.AddRange(msgB, msgC);
            await db.SaveChangesAsync();

            var fixedTs = new DateTime(2026, 12, 10, 12, 0, 0, DateTimeKind.Utc);
            foreach (var m in db.ChatMessages.Where(m => m.TransportId == matchId))
            {
                m.CreatedAt = fixedTs;
            }
            await db.SaveChangesAsync();
        }

        // Walk backwards with limit=1
        var p1 = (await (await passenger.GetAsync($"api/v1/Transports/{matchId}/messages?limit=1"))
            .Content.ReadFromJsonAsync<ChatMessagesResponse>())!;
        p1.HasMore.Should().BeTrue();
        p1.Items.Should().ContainSingle();

        var p2 = (await (await passenger.GetAsync($"api/v1/Transports/{matchId}/messages?limit=1&before={p1.OldestMessageId}"))
            .Content.ReadFromJsonAsync<ChatMessagesResponse>())!;
        p2.HasMore.Should().BeTrue();
        p2.Items.Should().ContainSingle();

        var p3 = (await (await passenger.GetAsync($"api/v1/Transports/{matchId}/messages?limit=1&before={p2.OldestMessageId}"))
            .Content.ReadFromJsonAsync<ChatMessagesResponse>())!;
        p3.HasMore.Should().BeFalse();
        p3.Items.Should().ContainSingle();

        var backOrderIds = new[] { p3.Items[0].Id, p2.Items[0].Id, p1.Items[0].Id };
        backOrderIds.Should().OnlyHaveUniqueItems();

        // Walk forwards from oldest with limit=1
        var f1 = (await (await passenger.GetAsync($"api/v1/Transports/{matchId}/messages?limit=1&after={backOrderIds[0]}"))
            .Content.ReadFromJsonAsync<ChatMessagesResponse>())!;
        f1.HasMore.Should().BeTrue();
        f1.Items.Should().ContainSingle(m => m.Id == backOrderIds[1]);

        var f2 = (await (await passenger.GetAsync($"api/v1/Transports/{matchId}/messages?limit=1&after={f1.NewestMessageId}"))
            .Content.ReadFromJsonAsync<ChatMessagesResponse>())!;
        f2.HasMore.Should().BeFalse();
        f2.Items.Should().ContainSingle(m => m.Id == backOrderIds[2]);
    }

    [Fact]
    public async Task ConversationsInbox_ReturnsPaginatedLatestActivityOrderUnreadCountsAndDeepLink()
    {
        var driver = CreateClient();
        var passengerA = CreateClient();
        var passengerB = CreateClient();
        using var anon = CreateClient();
        using var _d = driver;
        using var _a = passengerA;
        using var _b = passengerB;

        var driverToken = await RegisterAsync(driver, $"ib-d-{Guid.NewGuid():N}@rideshare.ee", "+372 5300 0001", "Jaan", "Juht");
        var pAToken = await RegisterAsync(passengerA, $"ib-a-{Guid.NewGuid():N}@rideshare.ee", "+372 5300 0002", "Anna", "Aas");
        var pBToken = await RegisterAsync(passengerB, $"ib-b-{Guid.NewGuid():N}@rideshare.ee", "+372 5300 0003", "Peeter", "Puu");

        driver.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", driverToken);
        passengerA.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", pAToken);
        passengerB.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", pBToken);

        // Unauthenticated gets 401
        (await anon.GetAsync("api/v1/Transports/conversations")).StatusCode
            .Should().Be(HttpStatusCode.Unauthorized);

        // Create a TransportOffer owned by driver
        var offerResp = await driver.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Raekoja 1" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Skoda", Model = "Octavia", Number = "111AAA" },
            AvailableSeatCount = 4,
            Price = 10m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(2)
        });
        offerResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var offer = (await offerResp.Content.ReadFromJsonAsync<TransportOfferModel>())!;

        // Passenger A requests first, Passenger B requests second (matchB has newer MatchCreatedAt)
        var reqA = (await (await passengerA.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{offer.Id}", new RequestForOfferRequest
        {
            PersonCount = 1,
            Price = 10m
        })).Content.ReadFromJsonAsync<TransportMatchModel>())!;
        await Task.Delay(20);

        var reqB = (await (await passengerB.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{offer.Id}", new RequestForOfferRequest
        {
            PersonCount = 1,
            Price = 10m
        })).Content.ReadFromJsonAsync<TransportMatchModel>())!;

        // Initially driver sees reqB before reqA (MatchCreatedAt descending)
        var initialInbox = (await (await driver.GetAsync("api/v1/Transports/conversations"))
            .Content.ReadFromJsonAsync<ConversationsResponse>())!;
        initialInbox.TotalCount.Should().Be(2);
        initialInbox.TotalUnreadCount.Should().Be(0);
        initialInbox.Items.Select(c => c.TransportId).Should().Equal(reqB.Id, reqA.Id);

        // Passenger A sends a message > 120 chars -> reqA jumps to top with truncated preview & UnreadCount=1
        var longText = new string('A', 130);
        (await passengerA.PostAsJsonAsync($"api/v1/Transports/{reqA.Id}/messages", new SendChatMessageRequest
        {
            Content = longText
        })).StatusCode.Should().Be(HttpStatusCode.Created);

        // Passenger B sends a shorter message earlier? Wait, ensure reqA is newest by sending on B first? No, B hasn't sent yet.
        // Driver checks inbox pageSize=1 (page 1 has reqA, TotalUnreadCount=1)
        var page1 = (await (await driver.GetAsync("api/v1/Transports/conversations?page=1&pageSize=1"))
            .Content.ReadFromJsonAsync<ConversationsResponse>())!;
        page1.TotalCount.Should().Be(2);
        page1.TotalPages.Should().Be(2);
        page1.HasMore.Should().BeTrue();
        page1.TotalUnreadCount.Should().Be(1);
        page1.Items.Should().ContainSingle();
        page1.Items[0].TransportId.Should().Be(reqA.Id);
        page1.Items[0].CounterpartName.Should().Be("Anna Aas");
        page1.Items[0].OriginCity.Should().Be("Tallinn");
        page1.Items[0].DestinationCity.Should().Be("Tartu");
        page1.Items[0].Role.Should().Be("Driver");
        page1.Items[0].MatchStatus.Should().Be("Submitted");
        page1.Items[0].UnreadCount.Should().Be(1);
        page1.Items[0].LastMessagePreview.Should().HaveLength(120).And.EndWith("...");

        // Driver gets notification with ?openChat={reqA.Id}
        var driverNotifs = (await (await driver.GetAsync("api/v1/Notifications?page=1&pageSize=20"))
            .Content.ReadFromJsonAsync<NotificationsResponse>())!;
        driverNotifs.Items.Should().Contain(n =>
            n.Type == "ChatMessageReceived"
            && n.RelatedTransportId == reqA.Id
            && n.LinkUrl == $"/transportoffers/{offer.Id}?openChat={reqA.Id}");

        // Page 2 has reqB
        var page2 = (await (await driver.GetAsync("api/v1/Transports/conversations?page=2&pageSize=1"))
            .Content.ReadFromJsonAsync<ConversationsResponse>())!;
        page2.HasMore.Should().BeFalse();
        page2.Items.Should().ContainSingle(c => c.TransportId == reqB.Id && c.CounterpartName == "Peeter Puu");

        // Mark reqA read -> TotalUnreadCount drops to 0
        (await driver.PostAsync($"api/v1/Transports/{reqA.Id}/messages/read", null)).StatusCode
            .Should().Be(HttpStatusCode.OK);
        var afterRead = (await (await driver.GetAsync("api/v1/Transports/conversations"))
            .Content.ReadFromJsonAsync<ConversationsResponse>())!;
        afterRead.TotalUnreadCount.Should().Be(0);
        afterRead.Items.First(c => c.TransportId == reqA.Id).UnreadCount.Should().Be(0);
    }

    [Fact]
    public async Task BroadcastToOffer_DeliversOnlyToAcceptedNonBlockedPassengersAndEnforcesAuth()
    {
        var driver = CreateClient();
        var passengerAccepted1 = CreateClient();
        var passengerAccepted2 = CreateClient();
        var passengerPending = CreateClient();
        var bystander = CreateClient();
        using var anon = CreateClient();
        using var _d = driver;
        using var _p1 = passengerAccepted1;
        using var _p2 = passengerAccepted2;
        using var _pp = passengerPending;
        using var _b = bystander;

        var driverToken = await RegisterAsync(driver, $"bc-d-{Guid.NewGuid():N}@rideshare.ee", "+372 5400 0001", "Mikk", "Mägi");
        var p1Token = await RegisterAsync(passengerAccepted1, $"bc-p1-{Guid.NewGuid():N}@rideshare.ee", "+372 5400 0002", "Liis", "Lepp");
        var p2Token = await RegisterAsync(passengerAccepted2, $"bc-p2-{Guid.NewGuid():N}@rideshare.ee", "+372 5400 0003", "Kadri", "Kask");
        var ppToken = await RegisterAsync(passengerPending, $"bc-pp-{Guid.NewGuid():N}@rideshare.ee", "+372 5400 0004", "Olev", "Oja");
        var bToken = await RegisterAsync(bystander, $"bc-by-{Guid.NewGuid():N}@rideshare.ee", "+372 5400 0005", "Tõnu", "Tuul");

        driver.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", driverToken);
        passengerAccepted1.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", p1Token);
        passengerAccepted2.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", p2Token);
        passengerPending.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", ppToken);
        bystander.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", bToken);

        var offerResp = await driver.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Pärnu", Address = "Rüütli 1" },
            Vehicle = new CreateUpdateVehicleModel { Make = "VW", Model = "Golf", Number = "222BBB" },
            AvailableSeatCount = 4,
            Price = 9m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(3)
        });
        offerResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var offer = (await offerResp.Content.ReadFromJsonAsync<TransportOfferModel>())!;

        // 401 unauthenticated
        (await anon.PostAsJsonAsync($"api/v1/TransportOffers/{offer.Id}/broadcast", new SendChatMessageRequest { Content = "Hi" }))
            .StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // 404 unknown offer
        (await driver.PostAsJsonAsync($"api/v1/TransportOffers/{Guid.NewGuid()}/broadcast", new SendChatMessageRequest { Content = "Hi" }))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);

        // 403 non-owner
        (await bystander.PostAsJsonAsync($"api/v1/TransportOffers/{offer.Id}/broadcast", new SendChatMessageRequest { Content = "Hi" }))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // Request seats for all 3 passengers; accept p1 & p2, leave pp pending
        var m1 = (await (await passengerAccepted1.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{offer.Id}", new RequestForOfferRequest { PersonCount = 1, Price = 9m }))
            .Content.ReadFromJsonAsync<TransportMatchModel>())!;
        var m2 = (await (await passengerAccepted2.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{offer.Id}", new RequestForOfferRequest { PersonCount = 1, Price = 9m }))
            .Content.ReadFromJsonAsync<TransportMatchModel>())!;
        var mPending = (await (await passengerPending.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{offer.Id}", new RequestForOfferRequest { PersonCount = 1, Price = 9m }))
            .Content.ReadFromJsonAsync<TransportMatchModel>())!;

        // Before any accepted match -> 409 Conflict
        (await driver.PostAsJsonAsync($"api/v1/TransportOffers/{offer.Id}/broadcast", new SendChatMessageRequest { Content = "Any passengers?" }))
            .StatusCode.Should().Be(HttpStatusCode.Conflict);

        (await driver.PostAsync($"api/v1/Transports/{m1.Id}/accept", null)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await driver.PostAsync($"api/v1/Transports/{m2.Id}/accept", null)).StatusCode.Should().Be(HttpStatusCode.OK);

        // 400 validation on empty or >1000 chars
        (await driver.PostAsJsonAsync($"api/v1/TransportOffers/{offer.Id}/broadcast", new SendChatMessageRequest { Content = "   " }))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await driver.PostAsJsonAsync($"api/v1/TransportOffers/{offer.Id}/broadcast", new SendChatMessageRequest { Content = new string('z', 1001) }))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Successful broadcast -> delivers to m1 and m2, NOT mPending
        var broadcastResp = await driver.PostAsJsonAsync(
            $"api/v1/TransportOffers/{offer.Id}/broadcast",
            new SendChatMessageRequest { Content = "Parked by the main entrance, 5 min late" });
        broadcastResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var broadcast = (await broadcastResp.Content.ReadFromJsonAsync<BroadcastOfferMessageResponse>())!;
        broadcast.OfferId.Should().Be(offer.Id);
        broadcast.DeliveredCount.Should().Be(2);
        broadcast.SkippedBlockedCount.Should().Be(0);
        broadcast.Messages.Select(m => m.TransportId).Should().BeEquivalentTo([m1.Id, m2.Id]);

        // Accepted passengers received message + deep-linked notification; pending passenger did NOT
        var p1Msgs = (await (await passengerAccepted1.GetAsync($"api/v1/Transports/{m1.Id}/messages")).Content.ReadFromJsonAsync<ChatMessagesResponse>())!;
        p1Msgs.Items.Should().ContainSingle(m => m.Content == "Parked by the main entrance, 5 min late");

        var p2Msgs = (await (await passengerAccepted2.GetAsync($"api/v1/Transports/{m2.Id}/messages")).Content.ReadFromJsonAsync<ChatMessagesResponse>())!;
        p2Msgs.Items.Should().ContainSingle(m => m.Content == "Parked by the main entrance, 5 min late");

        var ppMsgs = (await (await passengerPending.GetAsync($"api/v1/Transports/{mPending.Id}/messages")).Content.ReadFromJsonAsync<ChatMessagesResponse>())!;
        ppMsgs.Items.Should().BeEmpty();

        var p1Notifs = (await (await passengerAccepted1.GetAsync("api/v1/Notifications")).Content.ReadFromJsonAsync<NotificationsResponse>())!;
        p1Notifs.Items.Should().Contain(n =>
            n.Type == "ChatMessageReceived"
            && n.RelatedTransportId == m1.Id
            && n.LinkUrl == $"/transportoffers/{offer.Id}?openChat={m1.Id}");

        // If p2 blocks the driver, next broadcast skips p2 (delivers only to p1)
        var p2Profile = (await (await passengerAccepted2.GetAsync("api/v1/Account/Profile")).Content.ReadFromJsonAsync<UserProfile>())!;
        var m1Details = (await (await passengerAccepted1.GetAsync($"api/v1/TransportOffers/{offer.Id}")).Content.ReadFromJsonAsync<TransportOfferModel>())!;
        (await passengerAccepted2.PostAsJsonAsync("api/v1/Account/Blocks", new CreateUserBlockRequest { BlockedUserId = m1Details.UserId }))
            .StatusCode.Should().Be(HttpStatusCode.Created);

        var secondBroadcast = (await (await driver.PostAsJsonAsync(
            $"api/v1/TransportOffers/{offer.Id}/broadcast",
            new SendChatMessageRequest { Content = "Update 2" }))
            .Content.ReadFromJsonAsync<BroadcastOfferMessageResponse>())!;
        secondBroadcast.DeliveredCount.Should().Be(1);
        secondBroadcast.SkippedBlockedCount.Should().Be(1);
        secondBroadcast.Messages.Should().ContainSingle(m => m.TransportId == m1.Id);

        // If p1 also blocks driver -> all accepted passengers blocked -> 403 Forbidden
        (await passengerAccepted1.PostAsJsonAsync("api/v1/Account/Blocks", new CreateUserBlockRequest { BlockedUserId = m1Details.UserId }))
            .StatusCode.Should().Be(HttpStatusCode.Created);

        (await driver.PostAsJsonAsync($"api/v1/TransportOffers/{offer.Id}/broadcast", new SendChatMessageRequest { Content = "Blocked all" }))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);

        _ = p2Profile;
    }
}
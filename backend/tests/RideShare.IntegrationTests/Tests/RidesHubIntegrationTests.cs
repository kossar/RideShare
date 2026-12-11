using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using RideShare.API.Hubs;
using RideShare.Application.DTOs.Identity;
using RideShare.Application.DTOs.Location;
using RideShare.Application.DTOs.Notification;
using RideShare.Application.DTOs.Transport;
using RideShare.Application.DTOs.TransportNeed;
using RideShare.Application.DTOs.Vehicle;
using RideShare.IntegrationTests.Factories;
using Xunit;

namespace RideShare.IntegrationTests.Tests;

public class RidesHubIntegrationTests : IClassFixture<RideShareWebApplicationFactory>
{
    private readonly RideShareWebApplicationFactory _factory;

    public RidesHubIntegrationTests(RideShareWebApplicationFactory factory)
    {
        _factory = factory;
    }

    private HttpClient CreateClient() =>
        _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    private HubConnection CreateHubConnection(string? token, bool webSocketQueryTokenOnly = false)
    {
        var server = _factory.Server;
        var hubUri = webSocketQueryTokenOnly
            ? new Uri(server.BaseAddress, $"/hubs/rides?access_token={Uri.EscapeDataString(token ?? string.Empty)}")
            : new Uri(server.BaseAddress, "/hubs/rides");

        return new HubConnectionBuilder()
            .WithUrl(hubUri, options =>
            {
                options.HttpMessageHandlerFactory = _ => server.CreateHandler();
                if (!webSocketQueryTokenOnly)
                {
                    options.AccessTokenProvider = () => Task.FromResult(token);
                }

                if (webSocketQueryTokenOnly)
                {
                    options.Transports = HttpTransportType.WebSockets;
                    options.SkipNegotiation = true;
                    options.WebSocketFactory = async (context, cancellationToken) =>
                    {
                        var wsClient = server.CreateWebSocketClient();
                        return await wsClient.ConnectAsync(context.Uri, cancellationToken);
                    };
                }
            })
            .Build();
    }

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
            FirstName = firstName,
            LastName = lastName,
            PhoneNumber = phone
        });
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        var jwt = await resp.Content.ReadFromJsonAsync<JwtResponse>();
        return jwt!.Token;
    }

    private static async Task<T> WaitForEventAsync<T>(
        ConcurrentQueue<T> queue,
        Func<T, bool> predicate,
        TimeSpan? timeout = null)
    {
        var deadline = DateTime.UtcNow + (timeout ?? TimeSpan.FromSeconds(5));
        while (DateTime.UtcNow < deadline)
        {
            if (queue.FirstOrDefault(predicate) is { } match)
            {
                return match;
            }

            await Task.Delay(25);
        }

        throw new TimeoutException($"Timed out waiting for SignalR event of type {typeof(T).Name}.");
    }

    [Fact]
    public async Task HubConnection_RejectsUnauthenticatedAndInvalidTokens_AndAcceptsQueryStringAccessTokenOverWebSockets()
    {
        using var httpClient = CreateClient();

        // Unauthenticated connection fails with 401
        await using var unauthConn = CreateHubConnection(token: null);
        var unauthEx = await Assert.ThrowsAsync<HttpRequestException>(() => unauthConn.StartAsync());
        unauthEx.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // Tampered token fails with 401
        await using var invalidConn = CreateHubConnection(token: "not-a-valid-jwt");
        var invalidEx = await Assert.ThrowsAsync<HttpRequestException>(() => invalidConn.StartAsync());
        invalidEx.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // Valid JWT over WebSocket with ?access_token=... connects cleanly
        var token = await RegisterAsync(
            httpClient,
            $"ws-{Guid.NewGuid():N}@rideshare.ee",
            "+372 5400 0001",
            "Anna",
            "Aas");

        await using var wsConn = CreateHubConnection(token, webSocketQueryTokenOnly: true);
        await wsConn.StartAsync();
        wsConn.State.Should().Be(HubConnectionState.Connected);
    }

    [Fact]
    public async Task Hub_DeliversLiveEventsToAuthorizedParticipants_AndRejectsUnauthorizedJoins()
    {
        using var passengerClient = CreateClient();
        using var driverClient = CreateClient();
        using var bystanderClient = CreateClient();

        var passengerToken = await RegisterAsync(
            passengerClient,
            $"sp-{Guid.NewGuid():N}@rideshare.ee",
            "+372 5400 0011",
            "Liis",
            "Lepp");
        var driverToken = await RegisterAsync(
            driverClient,
            $"sd-{Guid.NewGuid():N}@rideshare.ee",
            "+372 5400 0012",
            "Kaur",
            "Kask");
        var bystanderToken = await RegisterAsync(
            bystanderClient,
            $"sb-{Guid.NewGuid():N}@rideshare.ee",
            "+372 5400 0013",
            "Peeter",
            "Puu");

        passengerClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", passengerToken);
        driverClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", driverToken);
        bystanderClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", bystanderToken);

        await using var passengerHub = CreateHubConnection(passengerToken);
        await using var driverHub = CreateHubConnection(driverToken);
        await using var bystanderHub = CreateHubConnection(bystanderToken);

        var passengerNotifications = new ConcurrentQueue<NotificationModel>();
        var driverNotifications = new ConcurrentQueue<NotificationModel>();
        var bystanderNotifications = new ConcurrentQueue<NotificationModel>();

        var passengerStatuses = new ConcurrentQueue<MatchStatusChangedEvent>();
        var driverStatuses = new ConcurrentQueue<MatchStatusChangedEvent>();
        var bystanderStatuses = new ConcurrentQueue<MatchStatusChangedEvent>();

        var passengerMessages = new ConcurrentQueue<ChatMessageModel>();
        var bystanderMessages = new ConcurrentQueue<ChatMessageModel>();

        passengerHub.On<NotificationModel>(RidesHub.Events.NotificationCreated, n => passengerNotifications.Enqueue(n));
        driverHub.On<NotificationModel>(RidesHub.Events.NotificationCreated, n => driverNotifications.Enqueue(n));
        bystanderHub.On<NotificationModel>(RidesHub.Events.NotificationCreated, n => bystanderNotifications.Enqueue(n));

        passengerHub.On<MatchStatusChangedEvent>(RidesHub.Events.MatchStatusChanged, e => passengerStatuses.Enqueue(e));
        driverHub.On<MatchStatusChangedEvent>(RidesHub.Events.MatchStatusChanged, e => driverStatuses.Enqueue(e));
        bystanderHub.On<MatchStatusChangedEvent>(RidesHub.Events.MatchStatusChanged, e => bystanderStatuses.Enqueue(e));

        passengerHub.On<ChatMessageModel>(RidesHub.Events.ChatMessageReceived, m => passengerMessages.Enqueue(m));
        bystanderHub.On<ChatMessageModel>(RidesHub.Events.ChatMessageReceived, m => bystanderMessages.Enqueue(m));

        await passengerHub.StartAsync();
        await driverHub.StartAsync();
        await bystanderHub.StartAsync();

        // Passenger creates a ride need
        var needResp = await passengerClient.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Raekoja 1" },
            PersonCount = 1,
            Price = 14m,
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(3)
        });
        needResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var need = await needResp.Content.ReadFromJsonAsync<TransportNeedModel>();

        // Driver submits an offer -> Passenger receives NotificationCreated + both receive MatchStatusChanged("Submitted")
        var offerResp = await driverClient.PostAsJsonAsync($"api/v1/Transports/offer-for-need/{need!.Id}", new OfferForNeedRequest
        {
            Vehicle = new CreateUpdateVehicleModel { Make = "Skoda", Model = "Octavia", Number = "555ABC" },
            AvailableSeatCount = 3,
            Price = 14m
        });
        offerResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var match = await offerResp.Content.ReadFromJsonAsync<TransportMatchModel>();
        var matchId = match!.Id;

        var offerNotif = await WaitForEventAsync(
            passengerNotifications,
            n => n.Type == "OfferReceived" && n.RelatedTransportId == matchId);
        offerNotif.IsRead.Should().BeFalse();

        var submittedForPassenger = await WaitForEventAsync(
            passengerStatuses,
            e => e.TransportId == matchId && e.Status == "Submitted");
        submittedForPassenger.TransportNeedId.Should().Be(need.Id);

        await WaitForEventAsync(
            driverStatuses,
            e => e.TransportId == matchId && e.Status == "Submitted");

        // Bystander cannot join the ride group (throws HubException) and cannot join unknown ride IDs
        await Assert.ThrowsAsync<HubException>(() => bystanderHub.InvokeAsync("JoinRide", matchId));
        await Assert.ThrowsAsync<HubException>(() => bystanderHub.InvokeAsync("JoinRide", Guid.NewGuid()));
        await Assert.ThrowsAsync<HubException>(() => bystanderHub.InvokeAsync("JoinRide", Guid.Empty));

        // Authorized participants join the ride chat group
        await passengerHub.InvokeAsync("JoinRide", matchId);
        await driverHub.InvokeAsync("JoinRide", matchId);

        // Driver sends a chat message -> Passenger receives ChatMessageReceived + NotificationCreated
        var sendMsgResp = await driverClient.PostAsJsonAsync($"api/v1/Transports/{matchId}/messages", new SendChatMessageRequest
        {
            Content = "Tere! Sõidan kell 9 välja."
        });
        sendMsgResp.StatusCode.Should().Be(HttpStatusCode.Created);

        var liveMsg = await WaitForEventAsync(
            passengerMessages,
            m => m.TransportId == matchId && m.Content == "Tere! Sõidan kell 9 välja.");
        liveMsg.SenderName.Should().Be("Kaur Kask");

        await WaitForEventAsync(
            passengerNotifications,
            n => n.Type == "ChatMessageReceived" && n.RelatedTransportId == matchId);

        // Passenger accepts the match -> Driver receives NotificationCreated + both receive MatchStatusChanged("Accepted")
        var acceptResp = await passengerClient.PostAsync($"api/v1/Transports/{matchId}/accept", null);
        acceptResp.StatusCode.Should().Be(HttpStatusCode.OK);

        await WaitForEventAsync(
            driverNotifications,
            n => n.Type == "MatchAccepted" && n.RelatedTransportId == matchId);
        await WaitForEventAsync(
            driverStatuses,
            e => e.TransportId == matchId && e.Status == "Accepted");
        await WaitForEventAsync(
            passengerStatuses,
            e => e.TransportId == matchId && e.Status == "Accepted");

        // Passenger completes the ride after StartAt passes -> both receive MatchStatusChanged("Completed")
        need.StartAt = DateTime.UtcNow.AddMinutes(-10);
        (await passengerClient.PutAsJsonAsync($"api/v1/TransportNeeds/{need.Id}", need)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await passengerClient.PostAsync($"api/v1/Transports/{matchId}/complete", null)).StatusCode.Should().Be(HttpStatusCode.OK);

        await WaitForEventAsync(
            driverStatuses,
            e => e.TransportId == matchId && e.Status == "Completed");
        await WaitForEventAsync(
            passengerStatuses,
            e => e.TransportId == matchId && e.Status == "Completed");

        // LeaveRide stops subsequent ChatMessageReceived deliveries to that connection
        await passengerHub.InvokeAsync("LeaveRide", matchId);
        var secondMsgResp = await driverClient.PostAsJsonAsync($"api/v1/Transports/{matchId}/messages", new SendChatMessageRequest
        {
            Content = "After leave"
        });
        secondMsgResp.StatusCode.Should().Be(HttpStatusCode.Created);

        await WaitForEventAsync(
            passengerNotifications,
            n => n.Type == "ChatMessageReceived" && n.Body == "After leave");
        passengerMessages.Should().NotContain(m => m.Content == "After leave");

        // Zero cross-user eavesdropping for bystander across all event types
        bystanderMessages.Should().BeEmpty();
        bystanderNotifications.Should().BeEmpty();
        bystanderStatuses.Should().BeEmpty();
    }
}
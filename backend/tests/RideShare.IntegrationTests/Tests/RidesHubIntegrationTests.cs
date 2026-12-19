using System.Collections.Concurrent;
using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using FluentAssertions;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.AspNetCore.TestHost;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using RideShare.API.Configuration;
using RideShare.API.Hubs;
using RideShare.Application.DTOs.Identity;
using RideShare.Application.DTOs.Location;
using RideShare.Application.DTOs.Notification;
using RideShare.Application.DTOs.Transport;
using RideShare.Application.DTOs.TransportNeed;
using RideShare.Application.DTOs.Vehicle;
using RideShare.Application.Interfaces;
using RideShare.Domain.Identity;
using RideShare.Infrastructure.Persistence;
using RideShare.IntegrationTests.Factories;
using RideShare.IntegrationTests.Helpers;
using Xunit;

namespace RideShare.IntegrationTests.Tests;

public partial class RidesHubIntegrationTests : IClassFixture<RideShareWebApplicationFactory>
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
        WebApplicationFactory<Program> factory,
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
        await factory.ConfirmUserEmailAsync(email);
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
            _factory,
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
            _factory,
            passengerClient,
            $"sp-{Guid.NewGuid():N}@rideshare.ee",
            "+372 5400 0011",
            "Liis",
            "Lepp");
        var driverToken = await RegisterAsync(
            _factory,
            driverClient,
            $"sd-{Guid.NewGuid():N}@rideshare.ee",
            "+372 5400 0012",
            "Kaur",
            "Kask");
        var bystanderToken = await RegisterAsync(
            _factory,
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
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var entity = await db.TransportNeed.SingleAsync(n => n.Id == need.Id);
            entity.StartAt = DateTime.UtcNow.AddMinutes(-10);
            await db.SaveChangesAsync();
        }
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

    private sealed class RecordingEmailSender : IEmailSender
    {
        public ConcurrentQueue<EmailMessage> Sent { get; } = new();

        public Task SendAsync(EmailMessage message, CancellationToken cancellationToken = default)
        {
            Sent.Enqueue(message);
            return Task.CompletedTask;
        }
    }

    [GeneratedRegex(@"https?://\S+/identity/reset-password\?\S+")]
    private static partial Regex ResetUrlRegex();

    private static HubConnection CreateHubConnectionForServer(
        TestServer server,
        string? token,
        bool webSocketQueryTokenOnly = false)
    {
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

    private static async Task WaitForDisconnectedAsync(
        HubConnection connection,
        TaskCompletionSource<bool> closedSignal,
        TimeSpan? timeout = null)
    {
        var effectiveTimeout = timeout ?? TimeSpan.FromSeconds(5);
        await Task.WhenAny(closedSignal.Task, Task.Delay(effectiveTimeout));

        var deadline = DateTime.UtcNow + effectiveTimeout;
        while (connection.State != HubConnectionState.Disconnected && DateTime.UtcNow < deadline)
        {
            await Task.Delay(25);
        }

        connection.State.Should().Be(HubConnectionState.Disconnected);
    }

    private static async Task AssertRejectedAndAbortedAsync(HubConnection connection, Func<Task> invoke)
    {
        var closedSignal = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        Task OnClosed(Exception? _)
        {
            closedSignal.TrySetResult(true);
            return Task.CompletedTask;
        }

        connection.Closed += OnClosed;
        try
        {
            var ex = await Assert.ThrowsAnyAsync<Exception>(invoke);
            (ex is HubException or OperationCanceledException or IOException).Should().BeTrue(
                $"expected SignalR rejection or connection abort exception, but got {ex.GetType().FullName}: {ex.Message}");
            await WaitForDisconnectedAsync(connection, closedSignal);
        }
        finally
        {
            connection.Closed -= OnClosed;
        }
    }

    [Fact]
    public async Task ActiveWebSocketConnections_AreDisconnectedAndRejected_OnLogoutSessionRevocationPasswordResetAndLockout()
    {
        var emailRecorder = new RecordingEmailSender();
        using var factory = _factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("test_database_name", $"hubrev_{Guid.NewGuid():N}");
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IEmailSender>();
                services.AddSingleton<IEmailSender>(emailRecorder);
            });
        });

        using var passengerClient = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var passengerClient2 = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var passengerClient3 = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var driverClient = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var adminClient = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var passengerEmail = $"hubp-{Guid.NewGuid():N}@rideshare.ee";
        var driverEmail = $"hubd-{Guid.NewGuid():N}@rideshare.ee";
        var adminEmail = $"huba-{Guid.NewGuid():N}@rideshare.ee";

        var session1 = await (await passengerClient.PostAsJsonAsync("api/v1/Account/Register", new Register
        {
            Email = passengerEmail,
            Password = "Password1!",
            PasswordConfirmation = "Password1!",
            FirstName = "Liis",
            LastName = "Lepp",
            PhoneNumber = "+372 5400 1001"
        })).Content.ReadFromJsonAsync<JwtResponse>();
        await factory.ConfirmUserEmailAsync(passengerEmail);
        var session2 = await (await passengerClient2.PostAsJsonAsync("api/v1/Account/Login", new Login
        {
            Email = passengerEmail,
            Password = "Password1!"
        })).Content.ReadFromJsonAsync<JwtResponse>();
        var session3 = await (await passengerClient3.PostAsJsonAsync("api/v1/Account/Login", new Login
        {
            Email = passengerEmail,
            Password = "Password1!"
        })).Content.ReadFromJsonAsync<JwtResponse>();

        var driverToken = await RegisterAsync(factory, driverClient, driverEmail, "+372 5400 1002", "Kaur", "Kask");

        passengerClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session1!.Token);
        passengerClient2.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session2!.Token);
        passengerClient3.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session3!.Token);
        driverClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", driverToken);

        // Create a ride match so we can verify JoinRide + ChatMessageReceived isolation
        var need = await (await passengerClient.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Raekoja 1" },
            PersonCount = 1,
            Price = 15m,
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(3)
        })).Content.ReadFromJsonAsync<TransportNeedModel>();

        var match = await (await driverClient.PostAsJsonAsync($"api/v1/Transports/offer-for-need/{need!.Id}", new OfferForNeedRequest
        {
            Vehicle = new CreateUpdateVehicleModel { Make = "Skoda", Model = "Octavia", Number = "777HUB" },
            AvailableSeatCount = 2,
            Price = 15m
        })).Content.ReadFromJsonAsync<TransportMatchModel>();
        var matchId = match!.Id;

        await using var ws1 = CreateHubConnectionForServer(factory.Server, session1.Token, webSocketQueryTokenOnly: true);
        await using var ws2 = CreateHubConnectionForServer(factory.Server, session2.Token, webSocketQueryTokenOnly: true);
        await using var ws3 = CreateHubConnectionForServer(factory.Server, session3.Token, webSocketQueryTokenOnly: true);

        var ws1Closed = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var ws2Closed = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var ws3Closed = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        ws1.Closed += _ => { ws1Closed.TrySetResult(true); return Task.CompletedTask; };
        ws2.Closed += _ => { ws2Closed.TrySetResult(true); return Task.CompletedTask; };
        ws3.Closed += _ => { ws3Closed.TrySetResult(true); return Task.CompletedTask; };

        var ws1Messages = new ConcurrentQueue<ChatMessageModel>();
        var ws2Messages = new ConcurrentQueue<ChatMessageModel>();
        var ws3Messages = new ConcurrentQueue<ChatMessageModel>();

        ws1.On<ChatMessageModel>(RidesHub.Events.ChatMessageReceived, m => ws1Messages.Enqueue(m));
        ws2.On<ChatMessageModel>(RidesHub.Events.ChatMessageReceived, m => ws2Messages.Enqueue(m));
        ws3.On<ChatMessageModel>(RidesHub.Events.ChatMessageReceived, m => ws3Messages.Enqueue(m));

        await ws1.StartAsync();
        await ws2.StartAsync();
        await ws3.StartAsync();

        await ws1.InvokeAsync("JoinRide", matchId);
        await ws2.InvokeAsync("JoinRide", matchId);
        await ws3.InvokeAsync("JoinRide", matchId);

        // 1. Revoke single session (session3) from session1 -> ws3 disconnects, ws1 & ws2 remain active
        var session3Id = new JwtSecurityTokenHandler()
            .ReadJwtToken(session3.Token)
            .Claims.First(c => c.Type == IdentityExtensions.SessionIdClaimType).Value;
        (await passengerClient.DeleteAsync($"api/v1/Account/Sessions/{session3Id}")).StatusCode.Should().Be(HttpStatusCode.NoContent);

        await WaitForDisconnectedAsync(ws3, ws3Closed);
        ws1.State.Should().Be(HubConnectionState.Connected);
        ws2.State.Should().Be(HubConnectionState.Connected);

        // Reconnect with revoked session3 JWT is rejected with 401
        await using var ws3Reconnect = CreateHubConnectionForServer(factory.Server, session3.Token);
        var ws3Ex = await Assert.ThrowsAsync<HttpRequestException>(() => ws3Reconnect.StartAsync());
        ws3Ex.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // Driver sends chat message -> ws1 and ws2 receive it, ws3 does NOT
        (await driverClient.PostAsJsonAsync($"api/v1/Transports/{matchId}/messages", new SendChatMessageRequest { Content = "Msg after revoke 3" }))
            .StatusCode.Should().Be(HttpStatusCode.Created);
        await WaitForEventAsync(ws1Messages, m => m.Content == "Msg after revoke 3");
        await WaitForEventAsync(ws2Messages, m => m.Content == "Msg after revoke 3");
        ws3Messages.Should().NotContain(m => m.Content == "Msg after revoke 3");

        // 2. RevokeOtherSessions from session1 -> ws2 disconnects, ws1 stays active
        (await passengerClient.DeleteAsync("api/v1/Account/Sessions")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        await WaitForDisconnectedAsync(ws2, ws2Closed);
        ws1.State.Should().Be(HubConnectionState.Connected);

        (await driverClient.PostAsJsonAsync($"api/v1/Transports/{matchId}/messages", new SendChatMessageRequest { Content = "Msg after revoke others" }))
            .StatusCode.Should().Be(HttpStatusCode.Created);
        await WaitForEventAsync(ws1Messages, m => m.Content == "Msg after revoke others");
        ws2Messages.Should().NotContain(m => m.Content == "Msg after revoke others");

        // 3. Logout from session1 -> ws1 disconnects and reconnect is rejected
        (await passengerClient.PostAsJsonAsync("api/v1/Account/Logout", new LogoutRequest())).StatusCode.Should().Be(HttpStatusCode.NoContent);
        await WaitForDisconnectedAsync(ws1, ws1Closed);

        await using var ws1Reconnect = CreateHubConnectionForServer(factory.Server, session1.Token);
        (await Assert.ThrowsAsync<HttpRequestException>(() => ws1Reconnect.StartAsync()))
            .StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // 4. ChangePassword disconnects active WebSocket
        var session4 = await (await passengerClient.PostAsJsonAsync("api/v1/Account/Login", new Login { Email = passengerEmail, Password = "Password1!" }))
            .Content.ReadFromJsonAsync<JwtResponse>();
        passengerClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session4!.Token);
        await using var ws4 = CreateHubConnectionForServer(factory.Server, session4.Token, webSocketQueryTokenOnly: true);
        var ws4Closed = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        ws4.Closed += _ => { ws4Closed.TrySetResult(true); return Task.CompletedTask; };
        await ws4.StartAsync();

        var chgResp = await passengerClient.PostAsJsonAsync("api/v1/Account/ChangePassword", new ChangePasswordRequest
        {
            CurrentPassword = "Password1!",
            NewPassword = "Password2!",
            ConfirmNewPassword = "Password2!"
        });
        chgResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var sessionAfterChg = (await chgResp.Content.ReadFromJsonAsync<JwtResponse>())!;
        await WaitForDisconnectedAsync(ws4, ws4Closed);

        await using var ws4Reconnect = CreateHubConnectionForServer(factory.Server, session4.Token);
        (await Assert.ThrowsAsync<HttpRequestException>(() => ws4Reconnect.StartAsync()))
            .StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // 5. ResetPassword disconnects active WebSocket
        await using var ws5 = CreateHubConnectionForServer(factory.Server, sessionAfterChg.Token, webSocketQueryTokenOnly: true);
        var ws5Closed = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        ws5.Closed += _ => { ws5Closed.TrySetResult(true); return Task.CompletedTask; };
        await ws5.StartAsync();

        (await passengerClient.PostAsJsonAsync("api/v1/Account/ForgotPassword", new ForgotPasswordRequest { Email = passengerEmail }))
            .StatusCode.Should().Be(HttpStatusCode.OK);
        var resetEmail = emailRecorder.Sent.Last(e => e.ToEmail == passengerEmail && e.Body.Contains("/identity/reset-password?", StringComparison.Ordinal));
        var resetQuery = QueryHelpers.ParseQuery(new Uri(ResetUrlRegex().Match(resetEmail.Body).Value).Query);
        (await passengerClient.PostAsJsonAsync("api/v1/Account/ResetPassword", new ResetPasswordRequest
        {
            Email = resetQuery["email"].ToString(),
            Token = resetQuery["token"].ToString(),
            NewPassword = "Password3!",
            ConfirmNewPassword = "Password3!"
        })).StatusCode.Should().Be(HttpStatusCode.OK);

        await WaitForDisconnectedAsync(ws5, ws5Closed);

        // 6. Admin LockUser disconnects active WebSocket
        await RegisterAsync(factory, adminClient, adminEmail, "+372 5400 1003", "Admin", "Mod");
        Guid passengerUserId;
        using (var scope = factory.Services.CreateScope())
        {
            var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<Role>>();
            if (!await roleManager.RoleExistsAsync("Admin"))
            {
                await roleManager.CreateAsync(new Role { Name = "Admin", DisplayName = "Admin" });
            }

            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
            var adminUser = await userManager.FindByEmailAsync(adminEmail);
            await userManager.AddToRoleAsync(adminUser!, "Admin");
            passengerUserId = (await userManager.FindByEmailAsync(passengerEmail))!.Id;
        }
        var adminJwt = (await (await adminClient.PostAsJsonAsync("api/v1/Account/Login", new Login { Email = adminEmail, Password = "Password1!" }))
            .Content.ReadFromJsonAsync<JwtResponse>())!;
        adminClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminJwt.Token);

        var session6 = (await (await passengerClient.PostAsJsonAsync("api/v1/Account/Login", new Login { Email = passengerEmail, Password = "Password3!" }))
            .Content.ReadFromJsonAsync<JwtResponse>())!;
        await using var ws6 = CreateHubConnectionForServer(factory.Server, session6.Token, webSocketQueryTokenOnly: true);
        var ws6Closed = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        ws6.Closed += _ => { ws6Closed.TrySetResult(true); return Task.CompletedTask; };
        await ws6.StartAsync();

        (await adminClient.PostAsync($"api/v1/Admin/users/{passengerUserId}/lock", null)).StatusCode.Should().Be(HttpStatusCode.OK);
        await WaitForDisconnectedAsync(ws6, ws6Closed);

        await using var ws6Reconnect = CreateHubConnectionForServer(factory.Server, session6.Token);
        (await Assert.ThrowsAsync<HttpRequestException>(() => ws6Reconnect.StartAsync()))
            .StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // 7. Unauthenticated failed-login lockout does NOT disconnect active WebSocket, while new connections are blocked during lockout
        (await adminClient.PostAsync($"api/v1/Admin/users/{passengerUserId}/unlock", null)).StatusCode.Should().Be(HttpStatusCode.OK);
        var session7 = (await (await passengerClient.PostAsJsonAsync("api/v1/Account/Login", new Login { Email = passengerEmail, Password = "Password3!" }))
            .Content.ReadFromJsonAsync<JwtResponse>())!;
        await using var ws7 = CreateHubConnectionForServer(factory.Server, session7.Token, webSocketQueryTokenOnly: true);
        var ws7Closed = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        ws7.Closed += _ => { ws7Closed.TrySetResult(true); return Task.CompletedTask; };
        await ws7.StartAsync();

        using var anonClient = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        HttpStatusCode lastStatus = HttpStatusCode.OK;
        for (var i = 0; i < 5; i++)
        {
            var resp = await anonClient.PostAsJsonAsync("api/v1/Account/Login", new Login { Email = passengerEmail, Password = "WrongPassword99!" });
            lastStatus = resp.StatusCode;
        }
        lastStatus.Should().Be(HttpStatusCode.Locked);
        ws7Closed.Task.IsCompleted.Should().BeFalse();
        ws7.State.Should().Be(HubConnectionState.Connected);

        await using var ws7Reconnect = CreateHubConnectionForServer(factory.Server, session7.Token);
        (await Assert.ThrowsAsync<HttpRequestException>(() => ws7Reconnect.StartAsync()))
            .StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task RidesHub_JoinRide_EnforcesSessionRevocationSecurityStampDeletionAndLockoutOnOpenSocket()
    {
        using var passengerClient = CreateClient();
        using var driverClient = CreateClient();

        var passengerEmail = $"jr-p-{Guid.NewGuid():N}@rideshare.ee";
        var driverEmail = $"jr-d-{Guid.NewGuid():N}@rideshare.ee";

        var passengerToken = await RegisterAsync(_factory, passengerClient, passengerEmail, "+372 5400 2001", "Mari", "Mets");
        var driverToken = await RegisterAsync(_factory, driverClient, driverEmail, "+372 5400 2002", "Jaan", "Juur");

        passengerClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", passengerToken);
        driverClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", driverToken);

        var need = await (await passengerClient.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Raekoja 1" },
            PersonCount = 1,
            Price = 12m,
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(3)
        })).Content.ReadFromJsonAsync<TransportNeedModel>();

        var match = await (await driverClient.PostAsJsonAsync($"api/v1/Transports/offer-for-need/{need!.Id}", new OfferForNeedRequest
        {
            Vehicle = new CreateUpdateVehicleModel { Make = "VW", Model = "Golf", Number = "888HUB" },
            AvailableSeatCount = 2,
            Price = 12m
        })).Content.ReadFromJsonAsync<TransportMatchModel>();
        var matchId = match!.Id;

        Guid passengerUserId;
        using (var scope = _factory.Services.CreateScope())
        {
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
            passengerUserId = (await userManager.FindByEmailAsync(passengerEmail))!.Id;
        }

        // Case 1: Session revoked out-of-band on open WebSocket -> JoinRide rejects and aborts socket
        await using (var wsRevoked = CreateHubConnection(passengerToken, webSocketQueryTokenOnly: true))
        {
            await wsRevoked.StartAsync();

            using (var scope = _factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                var tokens = await db.RefreshTokens.Where(t => t.UserId == passengerUserId && t.RevokedAt == null).ToListAsync();
                foreach (var t in tokens)
                {
                    t.Revoke(DateTime.UtcNow);
                }
                await db.SaveChangesAsync();
            }

            await AssertRejectedAndAbortedAsync(wsRevoked, () => wsRevoked.InvokeAsync("JoinRide", matchId));
        }

        // Re-login for Case 2: SecurityStamp rotated out-of-band -> JoinRide rejects and aborts socket
        var token2 = (await (await passengerClient.PostAsJsonAsync("api/v1/Account/Login", new Login { Email = passengerEmail, Password = "Password1!" }))
            .Content.ReadFromJsonAsync<JwtResponse>())!.Token;
        await using (var wsStamp = CreateHubConnection(token2, webSocketQueryTokenOnly: true))
        {
            await wsStamp.StartAsync();

            using (var scope = _factory.Services.CreateScope())
            {
                var userManager = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
                var user = await userManager.FindByIdAsync(passengerUserId.ToString());
                await userManager.UpdateSecurityStampAsync(user!);
            }

            await AssertRejectedAndAbortedAsync(wsStamp, () => wsStamp.InvokeAsync("JoinRide", matchId));
        }

        // Re-login for Case 3: User locked out out-of-band -> JoinRide rejects and aborts socket
        var token3 = (await (await passengerClient.PostAsJsonAsync("api/v1/Account/Login", new Login { Email = passengerEmail, Password = "Password1!" }))
            .Content.ReadFromJsonAsync<JwtResponse>())!.Token;
        await using (var wsLocked = CreateHubConnection(token3, webSocketQueryTokenOnly: true))
        {
            await wsLocked.StartAsync();

            using (var scope = _factory.Services.CreateScope())
            {
                var userManager = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
                var user = await userManager.FindByIdAsync(passengerUserId.ToString());
                await userManager.SetLockoutEnabledAsync(user!, true);
                await userManager.SetLockoutEndDateAsync(user!, DateTimeOffset.UtcNow.AddMinutes(30));
            }

            await AssertRejectedAndAbortedAsync(wsLocked, () => wsLocked.InvokeAsync("JoinRide", matchId));
        }

        // Unlock & re-login for Case 4: User soft-deleted out-of-band -> JoinRide rejects and aborts socket
        using (var scope = _factory.Services.CreateScope())
        {
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
            var user = await userManager.FindByIdAsync(passengerUserId.ToString());
            await userManager.SetLockoutEndDateAsync(user!, null);
        }

        var token4 = (await (await passengerClient.PostAsJsonAsync("api/v1/Account/Login", new Login { Email = passengerEmail, Password = "Password1!" }))
            .Content.ReadFromJsonAsync<JwtResponse>())!.Token;
        await using (var wsDeleted = CreateHubConnection(token4, webSocketQueryTokenOnly: true))
        {
            await wsDeleted.StartAsync();

            using (var scope = _factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                var user = await db.Users.SingleAsync(u => u.Id == passengerUserId);
                user.IsDeleted = true;
                user.DeletedAt = DateTime.UtcNow;
                await db.SaveChangesAsync();
            }

            await AssertRejectedAndAbortedAsync(wsDeleted, () => wsDeleted.InvokeAsync("JoinRide", matchId));
        }
    }

    [Fact]
    public async Task RidesHub_InvokeMethod_WhenSessionExpiredOrInvalidated_AbortsConnectionAndStopsRideChatBroadcasts()
    {
        using var passengerClient = CreateClient();
        using var driverClient = CreateClient();

        var passengerEmail = $"exp-p-{Guid.NewGuid():N}@rideshare.ee";
        var driverEmail = $"exp-d-{Guid.NewGuid():N}@rideshare.ee";

        var passengerToken = await RegisterAsync(_factory, passengerClient, passengerEmail, "+372 5400 3001", "Mari", "Mets");
        var driverToken = await RegisterAsync(_factory, driverClient, driverEmail, "+372 5400 3002", "Jaan", "Juur");

        passengerClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", passengerToken);
        driverClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", driverToken);

        var need = await (await passengerClient.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Raekoja 1" },
            PersonCount = 1,
            Price = 12m,
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(3)
        })).Content.ReadFromJsonAsync<TransportNeedModel>();

        var match = await (await driverClient.PostAsJsonAsync($"api/v1/Transports/offer-for-need/{need!.Id}", new OfferForNeedRequest
        {
            Vehicle = new CreateUpdateVehicleModel { Make = "VW", Model = "Golf", Number = "889HUB" },
            AvailableSeatCount = 2,
            Price = 12m
        })).Content.ReadFromJsonAsync<TransportMatchModel>();
        var matchId = match!.Id;

        Guid passengerUserId;
        using (var scope = _factory.Services.CreateScope())
        {
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
            passengerUserId = (await userManager.FindByEmailAsync(passengerEmail))!.Id;
        }

        await using var driverHub = CreateHubConnection(driverToken, webSocketQueryTokenOnly: true);
        var driverMessages = new ConcurrentQueue<ChatMessageModel>();
        driverHub.On<ChatMessageModel>(RidesHub.Events.ChatMessageReceived, m => driverMessages.Enqueue(m));
        await driverHub.StartAsync();
        await driverHub.InvokeAsync("JoinRide", matchId);

        // Case 1: Natural session expiration (RefreshToken.ExpiresAt <= nowUtc without explicit revocation)
        await using (var wsExpired = CreateHubConnection(passengerToken, webSocketQueryTokenOnly: true))
        {
            var expiredMessages = new ConcurrentQueue<ChatMessageModel>();
            wsExpired.On<ChatMessageModel>(RidesHub.Events.ChatMessageReceived, m => expiredMessages.Enqueue(m));

            await wsExpired.StartAsync();
            await wsExpired.InvokeAsync("JoinRide", matchId);

            (await driverClient.PostAsJsonAsync($"api/v1/Transports/{matchId}/messages", new SendChatMessageRequest
            {
                Content = "Before session expiry"
            })).StatusCode.Should().Be(HttpStatusCode.Created);

            await WaitForEventAsync(expiredMessages, m => m.Content == "Before session expiry");

            using (var scope = _factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                var tokens = await db.RefreshTokens
                    .Where(t => t.UserId == passengerUserId && t.RevokedAt == null)
                    .ToListAsync();
                foreach (var token in tokens)
                {
                    db.Entry(token).Property(t => t.ExpiresAt).CurrentValue = DateTime.UtcNow.AddMinutes(-5);
                }
                await db.SaveChangesAsync();
            }

            await AssertRejectedAndAbortedAsync(wsExpired, () => wsExpired.InvokeAsync("JoinRide", matchId));

            (await driverClient.PostAsJsonAsync($"api/v1/Transports/{matchId}/messages", new SendChatMessageRequest
            {
                Content = "After session expiry"
            })).StatusCode.Should().Be(HttpStatusCode.Created);

            await WaitForEventAsync(driverMessages, m => m.Content == "After session expiry");
            expiredMessages.Should().NotContain(m => m.Content == "After session expiry");
        }

        // Case 2: External session revocation without explicit SignalRConnectionRegistry disconnect
        var token2 = (await (await passengerClient.PostAsJsonAsync("api/v1/Account/Login", new Login { Email = passengerEmail, Password = "Password1!" }))
            .Content.ReadFromJsonAsync<JwtResponse>())!.Token;
        await using (var wsInvalidated = CreateHubConnection(token2, webSocketQueryTokenOnly: true))
        {
            var invalidatedMessages = new ConcurrentQueue<ChatMessageModel>();
            wsInvalidated.On<ChatMessageModel>(RidesHub.Events.ChatMessageReceived, m => invalidatedMessages.Enqueue(m));

            await wsInvalidated.StartAsync();
            await wsInvalidated.InvokeAsync("JoinRide", matchId);

            (await driverClient.PostAsJsonAsync($"api/v1/Transports/{matchId}/messages", new SendChatMessageRequest
            {
                Content = "Before external invalidation"
            })).StatusCode.Should().Be(HttpStatusCode.Created);

            await WaitForEventAsync(invalidatedMessages, m => m.Content == "Before external invalidation");

            using (var scope = _factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                var tokens = await db.RefreshTokens
                    .Where(t => t.UserId == passengerUserId && t.RevokedAt == null)
                    .ToListAsync();
                foreach (var token in tokens)
                {
                    token.Revoke(DateTime.UtcNow);
                }
                await db.SaveChangesAsync();
            }

            await AssertRejectedAndAbortedAsync(wsInvalidated, () => wsInvalidated.InvokeAsync("LeaveRide", Guid.NewGuid()));

            (await driverClient.PostAsJsonAsync($"api/v1/Transports/{matchId}/messages", new SendChatMessageRequest
            {
                Content = "After external invalidation"
            })).StatusCode.Should().Be(HttpStatusCode.Created);

            await WaitForEventAsync(driverMessages, m => m.Content == "After external invalidation");
            invalidatedMessages.Should().NotContain(m => m.Content == "After external invalidation");
        }
    }
}
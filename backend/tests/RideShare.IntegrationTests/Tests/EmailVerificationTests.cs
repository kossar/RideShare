using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using RideShare.Application.DTOs.Ad;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Identity;
using RideShare.Application.DTOs.Location;
using RideShare.Application.DTOs.Review;
using RideShare.Application.DTOs.TransportOffer;
using RideShare.Application.DTOs.Vehicle;
using RideShare.Application.Interfaces;
using RideShare.Infrastructure.Persistence;
using RideShare.Infrastructure.Services;
using RideShare.IntegrationTests.Factories;
using Xunit;

namespace RideShare.IntegrationTests.Tests;

public partial class EmailVerificationTests : IClassFixture<RideShareWebApplicationFactory>
{
    private readonly RideShareWebApplicationFactory _factory;

    public EmailVerificationTests(RideShareWebApplicationFactory factory)
    {
        _factory = factory;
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

    private sealed class RecordingEmailTransport : IEmailTransport
    {
        public ConcurrentQueue<EmailMessage> Delivered { get; } = new();
        private readonly TaskCompletionSource<EmailMessage> _verificationDelivered =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<EmailMessage> WaitForVerificationAsync(TimeSpan timeout) =>
            _verificationDelivered.Task.WaitAsync(timeout);

        public Task SendAsync(EmailMessage message, CancellationToken cancellationToken = default)
        {
            Delivered.Enqueue(message);
            if (message.Body.Contains("/identity/confirm-email?", StringComparison.Ordinal))
            {
                _verificationDelivered.TrySetResult(message);
            }
            return Task.CompletedTask;
        }
    }

    [GeneratedRegex(@"https?://\S+/identity/confirm-email\?\S+")]
    private static partial Regex ConfirmEmailUrlRegex();

    private (WebApplicationFactory<Program> Factory, RecordingEmailSender Recorder) CreateFactoryWithEmailRecorder(
        bool enableRateLimiting = false,
        int authPermitLimit = 10)
    {
        var recorder = new RecordingEmailSender();
        var factory = _factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("test_database_name", $"emailverify_{Guid.NewGuid():N}");
            builder.UseSetting("Frontend:BaseUrl", "https://rideshare.test");
            if (enableRateLimiting)
            {
                builder.UseSetting("RateLimiting:Enabled", "true");
                builder.UseSetting("RateLimiting:AuthPermitLimit", authPermitLimit.ToString(CultureInfo.InvariantCulture));
                builder.UseSetting("RateLimiting:AuthWindowSeconds", "60");
            }

            builder.ConfigureServices(services =>
            {
                services.RemoveAll<IEmailSender>();
                services.AddSingleton<IEmailSender>(recorder);
            });
        });

        return (factory, recorder);
    }

    private static (string Email, string Token) ExtractConfirmationParams(EmailMessage message)
    {
        var match = ConfirmEmailUrlRegex().Match(message.Body);
        match.Success.Should().BeTrue("verification email should contain an absolute confirmation URL");
        var uri = new Uri(match.Value);
        var query = QueryHelpers.ParseQuery(uri.Query);
        return (query["email"].ToString(), query["token"].ToString());
    }

    [Fact]
    public async Task Register_EnqueuesVerificationEmail_ConfirmEmail_UpdatesProfileAndPublicTrustSignals()
    {
        var (factory, recorder) = CreateFactoryWithEmailRecorder();
        using var _f = factory;
        using var driver = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var viewer = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var anon = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var driverEmail = $"verify_{Guid.NewGuid():N}@rideshare.ee";
        var regResp = await driver.PostAsJsonAsync("api/v1/Account/Register", new Register
        {
            Email = driverEmail,
            Password = "Password1!",
            PasswordConfirmation = "Password1!",
            Firstname = "Kadri",
            Lastname = "Kask",
            PhoneNumber = "+372 5111 2222"
        });
        regResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var driverJwt = (await regResp.Content.ReadFromJsonAsync<JwtResponse>())!.Token;
        driver.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", driverJwt);

        // Verification email was queued on Register
        recorder.Sent.Should().ContainSingle(e => e.ToEmail == driverEmail);
        var (parsedEmail, parsedToken) = ExtractConfirmationParams(recorder.Sent.Single());
        parsedEmail.Should().Be(driverEmail);
        parsedToken.Should().NotBeNullOrWhiteSpace();

        // Register a second (unverified) viewer user
        var viewerEmail = $"viewer_{Guid.NewGuid():N}@rideshare.ee";
        var viewerRegResp = await viewer.PostAsJsonAsync("api/v1/Account/Register", new Register
        {
            Email = viewerEmail,
            Password = "Password1!",
            PasswordConfirmation = "Password1!",
            Firstname = "Jüri",
            Lastname = "Tamm"
        });
        viewerRegResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var viewerJwt = (await viewerRegResp.Content.ReadFromJsonAsync<JwtResponse>())!.Token;
        viewer.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", viewerJwt);

        // Before confirmation: Profile, public summary, and offer show EmailConfirmed == false
        var profileBefore = await (await driver.GetAsync("api/v1/Account/Profile"))
            .Content.ReadFromJsonAsync<UserProfile>();
        profileBefore!.EmailConfirmed.Should().BeFalse();

        Guid driverUserId;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            driverUserId = db.Users.Single(u => u.Email == driverEmail).Id;
        }

        var summaryBefore = await (await anon.GetAsync($"api/v1/Reviews/user/{driverUserId}"))
            .Content.ReadFromJsonAsync<UserRatingSummaryModel>();
        summaryBefore!.EmailConfirmed.Should().BeFalse();

        var offerResp = await driver.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Raekoja 1" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Skoda", Model = "Octavia", Number = "123VRF" },
            AvailableSeatCount = 3,
            Price = 12m,
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(3)
        });
        offerResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var createdOffer = await offerResp.Content.ReadFromJsonAsync<TransportOfferModel>();

        var offersBefore = await (await anon.GetAsync("api/v1/TransportOffers?pageSize=50"))
            .Content.ReadFromJsonAsync<PagedResult<TransportAdListModel>>();
        offersBefore!.Items.Should().ContainSingle(o => o.Id == createdOffer!.Id && !o.PosterEmailConfirmed);

        // Confirm email anonymously via parsed token
        var confirmResp = await anon.PostAsJsonAsync("api/v1/Account/ConfirmEmail", new ConfirmEmailRequest
        {
            Email = parsedEmail,
            Token = parsedToken
        });
        confirmResp.StatusCode.Should().Be(HttpStatusCode.OK);

        // After confirmation: Profile, public rating summary, listing card, and offer detail show EmailConfirmed == true
        var profileAfter = await (await driver.GetAsync("api/v1/Account/Profile"))
            .Content.ReadFromJsonAsync<UserProfile>();
        profileAfter!.EmailConfirmed.Should().BeTrue();

        var summaryAfter = await (await anon.GetAsync($"api/v1/Reviews/user/{driverUserId}"))
            .Content.ReadFromJsonAsync<UserRatingSummaryModel>();
        summaryAfter!.EmailConfirmed.Should().BeTrue();

        var offersAfter = await (await anon.GetAsync("api/v1/TransportOffers?pageSize=50"))
            .Content.ReadFromJsonAsync<PagedResult<TransportAdListModel>>();
        offersAfter!.Items.Should().ContainSingle(o => o.Id == createdOffer!.Id && o.PosterEmailConfirmed);

        var detailAfter = await (await viewer.GetAsync($"api/v1/TransportOffers/{createdOffer!.Id}"))
            .Content.ReadFromJsonAsync<TransportOfferModel>();
        detailAfter!.Poster.Should().NotBeNull();
        detailAfter.Poster!.EmailConfirmed.Should().BeTrue();

        // Changing email via Profile resets EmailConfirmed back to false
        var updatedEmail = $"verify-new_{Guid.NewGuid():N}@rideshare.ee";
        var updateResp = await driver.PutAsJsonAsync("api/v1/Account/Profile", new UpdateProfileRequest
        {
            FirstName = "Kadri",
            LastName = "Kask",
            Email = updatedEmail,
            PhoneNumber = "+372 5111 2222"
        });
        updateResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var updatedProfile = await updateResp.Content.ReadFromJsonAsync<UserProfile>();
        updatedProfile!.EmailConfirmed.Should().BeFalse();
    }

    [Fact]
    public async Task ConfirmEmail_InvalidTokenOrUnknownUser_Returns400WithUniformMessage()
    {
        var (factory, _) = CreateFactoryWithEmailRecorder();
        using var _f = factory;
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var email = $"badconfirm_{Guid.NewGuid():N}@rideshare.ee";
        (await client.PostAsJsonAsync("api/v1/Account/Register", new Register
        {
            Email = email,
            Password = "Password1!",
            PasswordConfirmation = "Password1!",
            Firstname = "Test",
            Lastname = "User"
        })).StatusCode.Should().Be(HttpStatusCode.OK);

        var badTokenResp = await client.PostAsJsonAsync("api/v1/Account/ConfirmEmail", new ConfirmEmailRequest
        {
            Email = email,
            Token = "invalid-confirmation-token"
        });
        badTokenResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        badTokenResp.Content.Headers.ContentType?.MediaType.Should().Be("application/problem+json");
        var badTokenBody = await badTokenResp.Content.ReadFromJsonAsync<ProblemDetails>();

        var unknownUserResp = await client.PostAsJsonAsync("api/v1/Account/ConfirmEmail", new ConfirmEmailRequest
        {
            Email = $"nobody_{Guid.NewGuid():N}@rideshare.ee",
            Token = "invalid-confirmation-token"
        });
        unknownUserResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        unknownUserResp.Content.Headers.ContentType?.MediaType.Should().Be("application/problem+json");
        var unknownUserBody = await unknownUserResp.Content.ReadFromJsonAsync<ProblemDetails>();

        unknownUserBody!.Title.Should().Be(badTokenBody!.Title);
    }

    [Fact]
    public async Task ResendConfirmationEmail_WorksWhenUnverified_AndEnforcesRateLimit()
    {
        var (factory, recorder) = CreateFactoryWithEmailRecorder(enableRateLimiting: true, authPermitLimit: 2);
        using var _f = factory;
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var email = $"resend_{Guid.NewGuid():N}@rideshare.ee";
        var regResp = await client.PostAsJsonAsync("api/v1/Account/Register", new Register
        {
            Email = email,
            Password = "Password1!",
            PasswordConfirmation = "Password1!",
            Firstname = "Resend",
            Lastname = "User"
        });
        regResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var jwt = (await regResp.Content.ReadFromJsonAsync<JwtResponse>())!.Token;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", jwt);

        // Initial verification email queued
        recorder.Sent.Count(e => e.ToEmail == email).Should().Be(1);

        // Resend 1 & 2 succeed; 3rd hits rate limit (429)
        (await client.PostAsync("api/v1/Account/ResendConfirmationEmail", null))
            .StatusCode.Should().Be(HttpStatusCode.OK);
        (await client.PostAsync("api/v1/Account/ResendConfirmationEmail", null))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        var rateLimitedResp = await client.PostAsync("api/v1/Account/ResendConfirmationEmail", null);
        rateLimitedResp.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
        rateLimitedResp.Headers.Contains("Retry-After").Should().BeTrue();
        rateLimitedResp.Content.Headers.ContentType?.MediaType.Should().Be("application/problem+json");

        recorder.Sent.Count(e => e.ToEmail == email).Should().Be(3);

        // Confirm using the latest email token
        var latestMessage = recorder.Sent.Last(e => e.ToEmail == email);
        var (parsedEmail, parsedToken) = ExtractConfirmationParams(latestMessage);

        using var anon = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        (await anon.PostAsJsonAsync("api/v1/Account/ConfirmEmail", new ConfirmEmailRequest
        {
            Email = parsedEmail,
            Token = parsedToken
        })).StatusCode.Should().Be(HttpStatusCode.OK);

        var profile = await (await client.GetAsync("api/v1/Account/Profile"))
            .Content.ReadFromJsonAsync<UserProfile>();
        profile!.EmailConfirmed.Should().BeTrue();
    }

    [Fact]
    public async Task ResendConfirmationEmail_RequiresAuth_AndRejectsWhenAlreadyConfirmed()
    {
        var (factory, recorder) = CreateFactoryWithEmailRecorder();
        using var _f = factory;
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        // Unauthenticated -> 401
        (await client.PostAsync("api/v1/Account/ResendConfirmationEmail", null))
            .StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        var email = $"already_{Guid.NewGuid():N}@rideshare.ee";
        var regResp = await client.PostAsJsonAsync("api/v1/Account/Register", new Register
        {
            Email = email,
            Password = "Password1!",
            PasswordConfirmation = "Password1!",
            Firstname = "Already",
            Lastname = "Verified"
        });
        regResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var jwt = (await regResp.Content.ReadFromJsonAsync<JwtResponse>())!.Token;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", jwt);

        var (parsedEmail, parsedToken) = ExtractConfirmationParams(recorder.Sent.Single());
        (await client.PostAsJsonAsync("api/v1/Account/ConfirmEmail", new ConfirmEmailRequest
        {
            Email = parsedEmail,
            Token = parsedToken
        })).StatusCode.Should().Be(HttpStatusCode.OK);

        var resendAfterConfirm = await client.PostAsync("api/v1/Account/ResendConfirmationEmail", null);
        resendAfterConfirm.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Register_DeliversVerificationEmailThroughEmailBackgroundService()
    {
        var transport = new RecordingEmailTransport();
        using var factory = _factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("test_database_name", $"emailbg_{Guid.NewGuid():N}");
            builder.UseSetting("Frontend:BaseUrl", "https://rideshare.test");
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<IEmailTransport>();
                services.AddSingleton<IEmailTransport>(transport);
            });
        });

        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var email = $"bgverify_{Guid.NewGuid():N}@rideshare.ee";
        var regResp = await client.PostAsJsonAsync("api/v1/Account/Register", new Register
        {
            Email = email,
            Password = "Password1!",
            PasswordConfirmation = "Password1!",
            Firstname = "Worker",
            Lastname = "Check"
        });
        regResp.StatusCode.Should().Be(HttpStatusCode.OK);

        var delivered = await transport.WaitForVerificationAsync(TimeSpan.FromSeconds(5));
        delivered.ToEmail.Should().Be(email);
        delivered.Body.Should().Contain("https://rideshare.test/identity/confirm-email?");
    }
}
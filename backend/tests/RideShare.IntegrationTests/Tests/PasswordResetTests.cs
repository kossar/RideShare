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
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Identity;
using RideShare.Application.Interfaces;
using RideShare.IntegrationTests.Factories;
using Xunit;

namespace RideShare.IntegrationTests.Tests;

public partial class PasswordResetTests : IClassFixture<RideShareWebApplicationFactory>
{
    private readonly RideShareWebApplicationFactory _factory;

    public PasswordResetTests(RideShareWebApplicationFactory factory)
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

    [GeneratedRegex(@"https?://\S+/identity/reset-password\?\S+")]
    private static partial Regex ResetUrlRegex();

    private (WebApplicationFactory<Program> Factory, RecordingEmailSender Recorder) CreateFactoryWithEmailRecorder(
        bool enableRateLimiting = false,
        int authPermitLimit = 10)
    {
        var recorder = new RecordingEmailSender();
        var factory = _factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("test_database_name", $"pwdreset_{Guid.NewGuid():N}");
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

    [Fact]
    public async Task ForgotPassword_ExistingAndNonExistingEmails_ReturnIdentical200AndOnlyQueueEmailForExisting()
    {
        var (factory, recorder) = CreateFactoryWithEmailRecorder();
        using var _f = factory;
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var existingEmail = $"forgot_{Guid.NewGuid():N}@test.com";
        var regResp = await client.PostAsJsonAsync("api/v1/Account/Register", new Register
        {
            Email = existingEmail,
            Password = "Password1!",
            PasswordConfirmation = "Password1!",
            FirstName = "Reset",
            LastName = "Tester"
        });
        regResp.StatusCode.Should().Be(HttpStatusCode.OK);

        var existingResp = await client.PostAsJsonAsync("api/v1/Account/ForgotPassword", new ForgotPasswordRequest
        {
            Email = existingEmail
        });
        existingResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var existingBody = await existingResp.Content.ReadAsStringAsync();

        var nonExistingResp = await client.PostAsJsonAsync("api/v1/Account/ForgotPassword", new ForgotPasswordRequest
        {
            Email = $"missing_{Guid.NewGuid():N}@test.com"
        });
        nonExistingResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var nonExistingBody = await nonExistingResp.Content.ReadAsStringAsync();

        // Anti-enumeration: identical response payload for existing vs non-existing accounts
        nonExistingBody.Should().Be(existingBody);

        // Only the existing account received a queued reset email
        var resetEmails = recorder.Sent.Where(e => e.Body.Contains("/identity/reset-password?", StringComparison.Ordinal)).ToList();
        resetEmails.Should().ContainSingle();
        var email = resetEmails.Single();
        email.ToEmail.Should().Be(existingEmail);
        email.Body.Should().Contain("https://rideshare.test/identity/reset-password?");
    }

    [Fact]
    public async Task ResetPassword_ValidToken_UpdatesPassword_InvalidatesOldJwt_AllowsNewLogin_AndRejectsTokenReuse()
    {
        var (factory, recorder) = CreateFactoryWithEmailRecorder();
        using var _f = factory;
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var email = $"reset_{Guid.NewGuid():N}@test.com";
        var regResp = await client.PostAsJsonAsync("api/v1/Account/Register", new Register
        {
            Email = email,
            Password = "Password1!",
            PasswordConfirmation = "Password1!",
            FirstName = "Reset",
            LastName = "User"
        });
        regResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var initialAuth = (await regResp.Content.ReadFromJsonAsync<JwtResponse>())!;
        var initialJwt = initialAuth.Token;

        using var anonClient = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var secondLoginResp = await anonClient.PostAsJsonAsync("api/v1/Account/Login", new Login
        {
            Email = email,
            Password = "Password1!",
            DeviceName = "Second Device"
        });
        secondLoginResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var secondSessionAuth = (await secondLoginResp.Content.ReadFromJsonAsync<JwtResponse>())!;

        // Initial JWT works before password reset
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", initialJwt);
        (await client.GetAsync("api/v1/Account/Profile")).StatusCode.Should().Be(HttpStatusCode.OK);

        // Request reset email
        var forgotResp = await anonClient.PostAsJsonAsync("api/v1/Account/ForgotPassword", new ForgotPasswordRequest
        {
            Email = email
        });
        forgotResp.StatusCode.Should().Be(HttpStatusCode.OK);

        var resetEmails = recorder.Sent.Where(e => e.Body.Contains("/identity/reset-password?", StringComparison.Ordinal)).ToList();
        resetEmails.Should().ContainSingle();
        var sentEmail = resetEmails.Single();
        var match = ResetUrlRegex().Match(sentEmail.Body);
        match.Success.Should().BeTrue("reset email should contain an absolute reset URL");
        var uri = new Uri(match.Value);
        var query = QueryHelpers.ParseQuery(uri.Query);
        var parsedEmail = query["email"].ToString();
        var parsedToken = query["token"].ToString();

        parsedEmail.Should().Be(email);
        parsedToken.Should().NotBeNullOrWhiteSpace();

        // Reset password with valid token
        var resetResp = await anonClient.PostAsJsonAsync("api/v1/Account/ResetPassword", new ResetPasswordRequest
        {
            Email = parsedEmail,
            Token = parsedToken,
            NewPassword = "NewPassword2!",
            ConfirmNewPassword = "NewPassword2!"
        });
        resetResp.StatusCode.Should().Be(HttpStatusCode.OK);

        // Old JWT is immediately invalidated due to rotated SecurityStamp
        (await client.GetAsync("api/v1/Account/Profile")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // Old refresh tokens across all sessions are also revoked on password reset
        var oldRefreshResp = await anonClient.PostAsJsonAsync("api/v1/Account/Refresh", new RefreshTokenRequest
        {
            RefreshToken = initialAuth.RefreshToken
        });
        oldRefreshResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        var secondSessionRefreshResp = await anonClient.PostAsJsonAsync("api/v1/Account/Refresh", new RefreshTokenRequest
        {
            RefreshToken = secondSessionAuth.RefreshToken
        });
        secondSessionRefreshResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // Old password no longer works
        var oldLoginResp = await anonClient.PostAsJsonAsync("api/v1/Account/Login", new Login
        {
            Email = email,
            Password = "Password1!"
        });
        oldLoginResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // New password succeeds and yields a working JWT
        var newLoginResp = await anonClient.PostAsJsonAsync("api/v1/Account/Login", new Login
        {
            Email = email,
            Password = "NewPassword2!"
        });
        newLoginResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var newJwt = (await newLoginResp.Content.ReadFromJsonAsync<JwtResponse>())!.Token;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", newJwt);
        (await client.GetAsync("api/v1/Account/Profile")).StatusCode.Should().Be(HttpStatusCode.OK);

        // Reusing the already-consumed token fails with 400
        var reuseResp = await anonClient.PostAsJsonAsync("api/v1/Account/ResetPassword", new ResetPasswordRequest
        {
            Email = parsedEmail,
            Token = parsedToken,
            NewPassword = "AnotherPassword3!",
            ConfirmNewPassword = "AnotherPassword3!"
        });
        reuseResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task ResetPassword_InvalidTokenOrUnknownUserOrValidationFailure_Returns400()
    {
        var (factory, _) = CreateFactoryWithEmailRecorder();
        using var _f = factory;
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var email = $"invalidreset_{Guid.NewGuid():N}@test.com";
        var regResp = await client.PostAsJsonAsync("api/v1/Account/Register", new Register
        {
            Email = email,
            Password = "Password1!",
            PasswordConfirmation = "Password1!",
            FirstName = "Invalid",
            LastName = "Token"
        });
        regResp.StatusCode.Should().Be(HttpStatusCode.OK);

        // Invalid token for existing user -> 400
        var invalidTokenResp = await client.PostAsJsonAsync("api/v1/Account/ResetPassword", new ResetPasswordRequest
        {
            Email = email,
            Token = "not-a-valid-reset-token",
            NewPassword = "NewPassword2!",
            ConfirmNewPassword = "NewPassword2!"
        });
        invalidTokenResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        invalidTokenResp.Content.Headers.ContentType?.MediaType.Should().Be("application/problem+json");
        var invalidTokenBody = await invalidTokenResp.Content.ReadFromJsonAsync<ProblemDetails>();

        // Unknown email -> 400 with same generic error message
        var unknownUserResp = await client.PostAsJsonAsync("api/v1/Account/ResetPassword", new ResetPasswordRequest
        {
            Email = $"nobody_{Guid.NewGuid():N}@test.com",
            Token = "not-a-valid-reset-token",
            NewPassword = "NewPassword2!",
            ConfirmNewPassword = "NewPassword2!"
        });
        unknownUserResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        unknownUserResp.Content.Headers.ContentType?.MediaType.Should().Be("application/problem+json");
        var unknownUserBody = await unknownUserResp.Content.ReadFromJsonAsync<ProblemDetails>();
        unknownUserBody!.Title.Should().Be(invalidTokenBody!.Title);

        // Mismatched confirmation -> 400 validation failure
        var mismatchResp = await client.PostAsJsonAsync("api/v1/Account/ResetPassword", new ResetPasswordRequest
        {
            Email = email,
            Token = "some-token",
            NewPassword = "NewPassword2!",
            ConfirmNewPassword = "DifferentPassword3!"
        });
        mismatchResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Original password still works
        var loginResp = await client.PostAsJsonAsync("api/v1/Account/Login", new Login
        {
            Email = email,
            Password = "Password1!"
        });
        loginResp.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task ForgotAndResetPassword_WhenRateLimitExceeded_Returns429()
    {
        var (factory, _) = CreateFactoryWithEmailRecorder(enableRateLimiting: true, authPermitLimit: 2);
        using var _f = factory;
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var forgotPayload = new ForgotPasswordRequest { Email = "ratelimit@test.com" };
        (await client.PostAsJsonAsync("api/v1/Account/ForgotPassword", forgotPayload)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await client.PostAsJsonAsync("api/v1/Account/ForgotPassword", forgotPayload)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await client.PostAsJsonAsync("api/v1/Account/ForgotPassword", forgotPayload)).StatusCode.Should().Be(HttpStatusCode.TooManyRequests);

        var resetPayload = new ResetPasswordRequest
        {
            Email = "ratelimit@test.com",
            Token = "invalid-token",
            NewPassword = "NewPassword2!",
            ConfirmNewPassword = "NewPassword2!"
        };
        (await client.PostAsJsonAsync("api/v1/Account/ResetPassword", resetPayload)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await client.PostAsJsonAsync("api/v1/Account/ResetPassword", resetPayload)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await client.PostAsJsonAsync("api/v1/Account/ResetPassword", resetPayload)).StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
    }
}
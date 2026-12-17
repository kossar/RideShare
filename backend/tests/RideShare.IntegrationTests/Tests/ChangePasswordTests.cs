using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Device;
using RideShare.Application.DTOs.Identity;
using RideShare.Infrastructure.Persistence;
using RideShare.IntegrationTests.Factories;
using Xunit;

namespace RideShare.IntegrationTests.Tests;

public class ChangePasswordTests : IClassFixture<RideShareWebApplicationFactory>
{
    private readonly RideShareWebApplicationFactory _factory;

    public ChangePasswordTests(RideShareWebApplicationFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task ChangePassword_Unauthenticated_Returns401()
    {
        var client = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var resp = await client.PostAsJsonAsync("api/v1/Account/ChangePassword", new ChangePasswordRequest
        {
            CurrentPassword = "Password1!",
            NewPassword = "NewPassword2!",
            ConfirmNewPassword = "NewPassword2!"
        });
        resp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task ChangePassword_WrongCurrentPasswordAndValidChange_RevokesOldTokenAndUpdatesLogin()
    {
        var email = $"chgpwd_{Guid.NewGuid():N}@test.com";
        var client = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var regResp = await client.PostAsJsonAsync("api/v1/Account/Register", new Register
        {
            Email = email,
            Password = "Password1!",
            PasswordConfirmation = "Password1!",
            FirstName = "Pwd",
            LastName = "Tester"
        });
        regResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var initialJwt = (await regResp.Content.ReadFromJsonAsync<JwtResponse>())!.Token;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", initialJwt);

        // Wrong current password -> 400
        var wrongCurrentResp = await client.PostAsJsonAsync("api/v1/Account/ChangePassword", new ChangePasswordRequest
        {
            CurrentPassword = "WrongPassword1!",
            NewPassword = "NewPassword2!",
            ConfirmNewPassword = "NewPassword2!"
        });
        wrongCurrentResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Mismatched confirmation -> 400
        var mismatchResp = await client.PostAsJsonAsync("api/v1/Account/ChangePassword", new ChangePasswordRequest
        {
            CurrentPassword = "Password1!",
            NewPassword = "NewPassword2!",
            ConfirmNewPassword = "DifferentPassword3!"
        });
        mismatchResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Same as current password -> 400
        var samePwdResp = await client.PostAsJsonAsync("api/v1/Account/ChangePassword", new ChangePasswordRequest
        {
            CurrentPassword = "Password1!",
            NewPassword = "Password1!",
            ConfirmNewPassword = "Password1!"
        });
        samePwdResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Valid change -> 200 with refreshed JWT
        var okResp = await client.PostAsJsonAsync("api/v1/Account/ChangePassword", new ChangePasswordRequest
        {
            CurrentPassword = "Password1!",
            NewPassword = "NewPassword2!",
            ConfirmNewPassword = "NewPassword2!"
        });
        okResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var refreshedJwt = (await okResp.Content.ReadFromJsonAsync<JwtResponse>())!.Token;
        refreshedJwt.Should().NotBeNullOrWhiteSpace();
        refreshedJwt.Should().NotBe(initialJwt);

        // Old JWT is immediately revoked due to rotated SecurityStamp
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", initialJwt);
        (await client.GetAsync("api/v1/Account/Profile")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // Refreshed JWT works seamlessly
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", refreshedJwt);
        (await client.GetAsync("api/v1/Account/Profile")).StatusCode.Should().Be(HttpStatusCode.OK);

        // Old password fails login, new password succeeds
        var anon = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var oldLoginResp = await anon.PostAsJsonAsync("api/v1/Account/Login", new Login
        {
            Email = email,
            Password = "Password1!"
        });
        oldLoginResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        var newLoginResp = await anon.PostAsJsonAsync("api/v1/Account/Login", new Login
        {
            Email = email,
            Password = "NewPassword2!"
        });
        newLoginResp.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task ChangePassword_PreservesExistingOrExplicitDeviceNameOnMobileSession()
    {
        var email = $"chgpwd_device_{Guid.NewGuid():N}@test.com";
        var client = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var regResp = await client.PostAsJsonAsync("api/v1/Account/Register", new Register
        {
            Email = email,
            Password = "Password1!",
            PasswordConfirmation = "Password1!",
            FirstName = "Mobile",
            LastName = "User",
            DeviceName = "iPhone 16 Pro"
        });
        regResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var initialJwt = (await regResp.Content.ReadFromJsonAsync<JwtResponse>())!;

        // 1. Omitting DeviceName on ChangePassword retains the current session's friendly label
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", initialJwt.Token);
        var changeWithoutDevice = await client.PostAsJsonAsync("api/v1/Account/ChangePassword", new ChangePasswordRequest
        {
            CurrentPassword = "Password1!",
            NewPassword = "Password2!",
            ConfirmNewPassword = "Password2!"
        });
        changeWithoutDevice.StatusCode.Should().Be(HttpStatusCode.OK);
        var secondJwt = (await changeWithoutDevice.Content.ReadFromJsonAsync<JwtResponse>())!;

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", secondJwt.Token);
        var sessionsAfterFirstChange = (await (await client.GetAsync("api/v1/Account/Sessions"))
            .Content.ReadFromJsonAsync<PagedResult<SessionModel>>())!;
        sessionsAfterFirstChange.Items.Should().ContainSingle(s => s.DeviceName == "iPhone 16 Pro" && s.IsCurrent);

        // 2. Supplying explicit DeviceName on ChangePassword updates the session label
        var changeWithDevice = await client.PostAsJsonAsync("api/v1/Account/ChangePassword", new ChangePasswordRequest
        {
            CurrentPassword = "Password2!",
            NewPassword = "Password3!",
            ConfirmNewPassword = "Password3!",
            DeviceName = "iPhone 16 Pro (Personal)"
        });
        changeWithDevice.StatusCode.Should().Be(HttpStatusCode.OK);
        var thirdJwt = (await changeWithDevice.Content.ReadFromJsonAsync<JwtResponse>())!;

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", thirdJwt.Token);
        var sessionsAfterSecondChange = (await (await client.GetAsync("api/v1/Account/Sessions"))
            .Content.ReadFromJsonAsync<PagedResult<SessionModel>>())!;
        sessionsAfterSecondChange.Items.Should().ContainSingle(s => s.DeviceName == "iPhone 16 Pro (Personal)" && s.IsCurrent);
    }

    [Fact]
    public async Task ChangePassword_RevokesAllPriorRefreshTokensAcrossSessions_AndIssuesWorkingReplacementSession()
    {
        var email = $"chgpwd_rt_{Guid.NewGuid():N}@test.com";
        var client = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var regResp = await client.PostAsJsonAsync("api/v1/Account/Register", new Register
        {
            Email = email,
            Password = "Password1!",
            PasswordConfirmation = "Password1!",
            FirstName = "Session",
            LastName = "Tester",
            DeviceName = "Device One"
        });
        regResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var session1 = (await regResp.Content.ReadFromJsonAsync<JwtResponse>())!;

        var secondLoginResp = await client.PostAsJsonAsync("api/v1/Account/Login", new Login
        {
            Email = email,
            Password = "Password1!",
            DeviceName = "Device Two"
        });
        secondLoginResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var session2 = (await secondLoginResp.Content.ReadFromJsonAsync<JwtResponse>())!;

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session1.Token);
        var changeResp = await client.PostAsJsonAsync("api/v1/Account/ChangePassword", new ChangePasswordRequest
        {
            CurrentPassword = "Password1!",
            NewPassword = "NewPassword2!",
            ConfirmNewPassword = "NewPassword2!"
        });
        changeResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var replacementSession = (await changeResp.Content.ReadFromJsonAsync<JwtResponse>())!;

        // Prior refresh tokens from all sessions are rejected on Refresh
        using var anonClient = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var refreshSession1 = await anonClient.PostAsJsonAsync("api/v1/Account/Refresh", new RefreshTokenRequest
        {
            RefreshToken = session1.RefreshToken!
        });
        refreshSession1.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        var refreshSession2 = await anonClient.PostAsJsonAsync("api/v1/Account/Refresh", new RefreshTokenRequest
        {
            RefreshToken = session2.RefreshToken!
        });
        refreshSession2.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // Replacement refresh token works and is the only active session
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", replacementSession.Token);
        var sessions = (await (await client.GetAsync("api/v1/Account/Sessions"))
            .Content.ReadFromJsonAsync<PagedResult<SessionModel>>())!;
        sessions.Items.Should().ContainSingle(s => s.DeviceName == "Device One" && s.IsCurrent);

        var refreshReplacement = await anonClient.PostAsJsonAsync("api/v1/Account/Refresh", new RefreshTokenRequest
        {
            RefreshToken = replacementSession.RefreshToken!
        });
        refreshReplacement.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task ChangePassword_RepeatedInvalidCurrentPassword_LocksAccountPersistsLockoutAndRevokesSessionsAndDevices()
    {
        var email = $"chgpwd-lockout-{Guid.NewGuid():N}@test.com";
        var pushToken = $"fcm-chgpwd-lockout-token-{Guid.NewGuid():N}-padding";

        using var session1Client = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var regResp = await session1Client.PostAsJsonAsync("api/v1/Account/Register", new Register
        {
            Email = email,
            Password = "Password1!",
            PasswordConfirmation = "Password1!",
            FirstName = "Lockout",
            LastName = "Tester",
            DeviceName = "Device One"
        });
        regResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var session1Jwt = (await regResp.Content.ReadFromJsonAsync<JwtResponse>())!;

        using var session2Client = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var loginResp = await session2Client.PostAsJsonAsync("api/v1/Account/Login", new Login
        {
            Email = email,
            Password = "Password1!",
            DeviceName = "Device Two"
        });
        loginResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var session2Jwt = (await loginResp.Content.ReadFromJsonAsync<JwtResponse>())!;

        session1Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session1Jwt.Token);
        session2Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session2Jwt.Token);

        // Register a push device so we verify device revocation on lockout
        var registerDeviceResp = await session1Client.PostAsJsonAsync("api/v1/Devices", new RegisterDeviceRequest
        {
            Platform = "Android",
            PushToken = pushToken,
            DeviceName = "Pixel 9"
        });
        registerDeviceResp.StatusCode.Should().Be(HttpStatusCode.OK);

        // First 4 invalid CurrentPassword attempts return 400 BadRequest (invalid_credentials)
        for (var attempt = 1; attempt <= 4; attempt++)
        {
            var resp = await session1Client.PostAsJsonAsync("api/v1/Account/ChangePassword", new ChangePasswordRequest
            {
                CurrentPassword = $"WrongPassword{attempt}!",
                NewPassword = "NewPassword2!",
                ConfirmNewPassword = "NewPassword2!"
            });
            resp.StatusCode.Should().Be(HttpStatusCode.BadRequest);
            var body = await resp.Content.ReadAsStringAsync();
            body.Should().Contain(ApiErrorCodes.InvalidCredentials);
        }

        // 5th invalid CurrentPassword attempt triggers Identity lockout -> 423 Locked (account_locked)
        var lockoutResp = await session1Client.PostAsJsonAsync("api/v1/Account/ChangePassword", new ChangePasswordRequest
        {
            CurrentPassword = "WrongPassword5!",
            NewPassword = "NewPassword2!",
            ConfirmNewPassword = "NewPassword2!"
        });
        lockoutResp.StatusCode.Should().Be(HttpStatusCode.Locked);
        var lockoutBody = await lockoutResp.Content.ReadAsStringAsync();
        lockoutBody.Should().Contain(ApiErrorCodes.AccountLocked);
        lockoutBody.Should().NotContain("\"token\"");

        // Verify lockout state, revoked refresh tokens, and soft-deleted push devices persisted in DB
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var user = db.Users.Single(u => u.Id == session1Jwt.UserId);
            user.LockoutEnd.Should().NotBeNull();
            user.LockoutEnd!.Value.Should().BeAfter(DateTimeOffset.UtcNow);

            var activeTokens = db.RefreshTokens
                .Where(t => t.UserId == session1Jwt.UserId && t.RevokedAt == null)
                .ToList();
            activeTokens.Should().BeEmpty();

            var activeDevices = db.UserDevices
                .Where(d => d.UserId == session1Jwt.UserId && !d.IsDeleted)
                .ToList();
            activeDevices.Should().BeEmpty();
        }

        // Existing access tokens for both sessions are rejected (401 Unauthorized)
        (await session1Client.GetAsync("api/v1/Account/Profile")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await session2Client.GetAsync("api/v1/Account/Profile")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // Existing refresh tokens for both sessions are rejected (401 Unauthorized)
        using var anonClient = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var refreshSession1 = await anonClient.PostAsJsonAsync("api/v1/Account/Refresh", new RefreshTokenRequest
        {
            RefreshToken = session1Jwt.RefreshToken!
        });
        refreshSession1.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        var refreshSession2 = await anonClient.PostAsJsonAsync("api/v1/Account/Refresh", new RefreshTokenRequest
        {
            RefreshToken = session2Jwt.RefreshToken!
        });
        refreshSession2.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // Subsequent login with the original valid password is also blocked with 423 Locked
        var loginAfterLockout = await anonClient.PostAsJsonAsync("api/v1/Account/Login", new Login
        {
            Email = email,
            Password = "Password1!"
        });
        loginAfterLockout.StatusCode.Should().Be(HttpStatusCode.Locked);
        var loginLockoutBody = await loginAfterLockout.Content.ReadAsStringAsync();
        loginLockoutBody.Should().Contain(ApiErrorCodes.AccountLocked);
    }
}
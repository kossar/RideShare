using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Identity;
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
}
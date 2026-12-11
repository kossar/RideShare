using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using RideShare.Application.DTOs.Identity;
using RideShare.IntegrationTests.Factories;
using RideShare.IntegrationTests.Helpers;
using Xunit;
using Xunit.Abstractions;

namespace RideShare.IntegrationTests.Tests;

public class AccountControllerTests : IClassFixture<RideShareWebApplicationFactory>
{
    private readonly RideShareWebApplicationFactory _factory;
    private readonly HttpClient _client;
    private readonly ITestOutputHelper _testOutputHelper;

    public AccountControllerTests(RideShareWebApplicationFactory factory, ITestOutputHelper testOutputHelper)
    {
        _factory = factory;
        _testOutputHelper = testOutputHelper;
        _client = factory
            .WithWebHostBuilder(builder =>
            {
                builder.UseSetting("test_database_name", "test_db");
            })
            .CreateClient(new WebApplicationFactoryClientOptions()
            {
                // dont follow redirects
                AllowAutoRedirect = false
            }
            );
    }


    #region Register

    [Fact]
    public async Task Register_ShouldRegister()
    {
        // ARRANGE 
        var uri = "api/v1/Account/Register";

        var dto = new Register
        {
            Email = "test1@test.ee",
            Password = "Test1234",
            PasswordConfirmation = "Test1234",
            FirstName = "Test",
            LastName = "Kasutaja"
        };
        // ACT
        var response = await _client.PostAsJsonAsync(uri, dto);

        // ASSERT
        var body = await response.Content.ReadAsStringAsync();
        _testOutputHelper.WriteLine(response.StatusCode.ToString());
        var data = JsonHelper.DeserializeWithWebDefaults<JwtResponse>(body);

        response.EnsureSuccessStatusCode();
        Assert.NotNull(data?.Token);
        Assert.Equal(dto.FirstName, data?.FirstName);
        Assert.Equal(dto.LastName, data?.LastName);
    }

    [Fact]
    public async Task Register_AcceptsLegacyLowercaseFirstnameLastname_AndReturnsCamelCaseFirstNameLastName()
    {
        var email = $"legacy-case-{Guid.NewGuid():N}@test.ee";
        var response = await _client.PostAsJsonAsync("api/v1/Account/Register", new
        {
            email,
            password = "Test1234",
            passwordConfirmation = "Test1234",
            firstname = "Mari",
            lastname = "Tamm"
        });

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var json = await response.Content.ReadAsStringAsync();
        using var parsed = System.Text.Json.JsonDocument.Parse(json);
        parsed.RootElement.GetProperty("firstName").GetString().Should().Be("Mari");
        parsed.RootElement.GetProperty("lastName").GetString().Should().Be("Tamm");
        parsed.RootElement.TryGetProperty("firstname", out _).Should().BeFalse();
        parsed.RootElement.TryGetProperty("lastname", out _).Should().BeFalse();
    }

    [Fact]
    public async Task Register_WithNonAlphaNumericPassword_ShouldRegister()
    {
        // ARRANGE 
        var uri = "api/v1/Account/Register";

        var dto = new Register
        {
            Email = "test2@test.ee",
            Password = "T.est123",
            PasswordConfirmation = "T.est123",
            FirstName = "Test",
            LastName = "Kasutaja"
        };
        // ACT
        var response = await _client.PostAsJsonAsync(uri, dto);

        // ASSERT
        var body = await response.Content.ReadAsStringAsync();
        _testOutputHelper.WriteLine(response.StatusCode.ToString());
        var data = JsonHelper.DeserializeWithWebDefaults<JwtResponse>(body);

        response.EnsureSuccessStatusCode();
        Assert.NotNull(data?.Token);
        Assert.Equal(dto.FirstName, data?.FirstName);
        Assert.Equal(dto.LastName, data?.LastName);
    }

    [Fact]
    public async Task Register_WithLongPassword_ShouldRegister()
    {
        // ARRANGE 
        var uri = "api/v1/Account/Register";

        var dto = new Register
        {
            Email = "test3@test.ee",
            Password = "T.est123T.est123T.est123T.est123",
            PasswordConfirmation = "T.est123T.est123T.est123T.est123",
            FirstName = "Test",
            LastName = "Kasutaja"
        };
        // ACT
        var response = await _client.PostAsJsonAsync(uri, dto);

        // ASSERT
        var body = await response.Content.ReadAsStringAsync();
        _testOutputHelper.WriteLine(response.StatusCode.ToString());
        var data = JsonHelper.DeserializeWithWebDefaults<JwtResponse>(body);

        response.EnsureSuccessStatusCode();
        Assert.NotNull(data?.Token);
        Assert.Equal(dto.FirstName, data?.FirstName);
        Assert.Equal(dto.LastName, data?.LastName);
    }



    [Fact]
    public async Task Register_EmailExists_ShouldNotRegister()
    {
        // ARRANGE 
        var uri = "api/v1/Account/Register";

        var firstDto = new Register
        {
            Email = "testFirst@test.ee",
            Password = "Test1234",
            PasswordConfirmation = "Test1234",
            FirstName = "Test",
            LastName = "Kasutaja"
        };

        var secondDto = new Register
        {
            Email = "testFirst@test.ee",
            Password = "Test1234",
            PasswordConfirmation = "Test1234",
            FirstName = "Test 2",
            LastName = "Kasutaja 2"
        };
        // ACT
        var firstResponse = await _client.PostAsJsonAsync(uri, firstDto);
        var responseWithDuplicate = await _client.PostAsJsonAsync(uri, secondDto);

        // ASSERT
        var body = await firstResponse.Content.ReadAsStringAsync();
        _testOutputHelper.WriteLine(firstResponse.StatusCode.ToString());
        var firstResponseData = JsonHelper.DeserializeWithWebDefaults<JwtResponse>(body);
        firstResponse.EnsureSuccessStatusCode();

        Assert.NotNull(firstResponseData?.Token);
        Assert.Equal(firstDto.FirstName, firstResponseData?.FirstName);
        Assert.Equal(firstDto.LastName, firstResponseData?.LastName);

        Assert.Equal(HttpStatusCode.BadRequest, responseWithDuplicate.StatusCode);
    }

    [Fact]
    public async Task Register_NoUpperCaseInPassword_ShouldNotRegister()
    {
        // ARRANGE 
        var uri = "api/v1/Account/Register";

        var dto = new Register
        {
            Email = "test5@test.ee",
            Password = "test123",
            PasswordConfirmation = "test123",
            FirstName = "Test",
            LastName = "Kasutaja"
        };
        // ACT
        var response = await _client.PostAsJsonAsync(uri, dto);

        // ASSERT
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }


    [Fact]
    public async Task Register_NoLowerCaseInPassword_ShouldNotRegister()
    {
        // ARRANGE 
        var uri = "api/v1/Account/Register";

        var dto = new Register
        {
            Email = "test6@test.ee",
            Password = "TEST123",
            PasswordConfirmation = "TEST123",
            FirstName = "Test",
            LastName = "Kasutaja"
        };
        // ACT
        var response = await _client.PostAsJsonAsync(uri, dto);

        // ASSERT
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Register_NoNumberInPassword_ShouldNotRegister()
    {
        // ARRANGE 
        var uri = "api/v1/Account/Register";

        var dto = new Register
        {
            Email = "test7@test.ee",
            Password = "Testiiiii",
            PasswordConfirmation = "Testiiiii",
            FirstName = "Test",
            LastName = "Kasutaja"
        };
        // ACT
        var response = await _client.PostAsJsonAsync(uri, dto);

        // ASSERT
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Register_PasswordNotMatching_ShouldNotRegister()
    {
        // ARRANGE 
        var uri = "api/v1/Account/Register";

        var dto = new Register
        {
            Email = "test8@test.ee",
            Password = "Test122",
            PasswordConfirmation = "Test123",
            FirstName = "Test",
            LastName = "Kasutaja"
        };
        // ACT
        var response = await _client.PostAsJsonAsync(uri, dto);

        // ASSERT
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Register_TooShortPassword_ShouldNotRegister()
    {
        // ARRANGE 
        var uri = "api/v1/Account/Register";

        var dto = new Register
        {
            Email = "test9@test.ee",
            Password = "Test123",
            PasswordConfirmation = "Test123",
            FirstName = "Test",
            LastName = "Kasutaja"
        };
        // ACT
        var response = await _client.PostAsJsonAsync(uri, dto);

        // ASSERT
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Register_NoFirstName_ShouldNotRegister()
    {
        // ARRANGE 
        var uri = "api/v1/Account/Register";

        var dto = new Register
        {
            Email = "test10@test.ee",
            Password = "Test123",
            PasswordConfirmation = "Test123",
            FirstName = string.Empty,
            LastName = "Kasutaja"
        };
        // ACT
        var response = await _client.PostAsJsonAsync(uri, dto);

        // ASSERT
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Register_NoLastName_ShouldNotRegister()
    {
        // ARRANGE 
        var uri = "api/v1/Account/Register";

        var dto = new Register
        {
            Email = "test11@test.ee",
            Password = "Test123",
            PasswordConfirmation = "Test123",
            FirstName = "Test",
            LastName = string.Empty
        };
        // ACT
        var response = await _client.PostAsJsonAsync(uri, dto);

        // ASSERT
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Register_InCorrectEmail_WithoutAt_ShouldNotRegister()
    {
        // ARRANGE 
        var uri = "api/v1/Account/Register";

        var dto = new Register
        {
            Email = "test12test.ee",
            Password = "Test123",
            PasswordConfirmation = "Test123",
            FirstName = "Test",
            LastName = "Kasutaja"
        };
        // ACT
        var response = await _client.PostAsJsonAsync(uri, dto);

        // ASSERT
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    #endregion

    #region Login

    [Fact]
    public async Task Login_ExistingUser_ShouldLogIn()
    {
        // ARRANGE 
        var registerUri = "api/v1/Account/Register";

        var registerDto = new Register
        {
            Email = "test14@test.ee",
            Password = "Test1234",
            PasswordConfirmation = "Test1234",
            FirstName = "Test",
            LastName = "Kasutaja"
        };

        var loginUri = "api/v1/Account/Login";

        var loginDto = new Login()
        {
            Email = "test14@test.ee",
            Password = "Test1234"
        };
        // ACT
        var registerResponse = await _client.PostAsJsonAsync(registerUri, registerDto);

        var loginResponse = await _client.PostAsJsonAsync(loginUri, loginDto);

        // ASSERT
        registerResponse.EnsureSuccessStatusCode();


        var body = await loginResponse.Content.ReadAsStringAsync();
        _testOutputHelper.WriteLine(loginResponse.StatusCode.ToString());
        var loginResponseData = JsonHelper.DeserializeWithWebDefaults<JwtResponse>(body);

        loginResponse.EnsureSuccessStatusCode();
        Assert.NotNull(loginResponseData?.Token);
        Assert.False(string.IsNullOrWhiteSpace(loginResponseData?.RefreshToken));
        Assert.Equal(registerDto.FirstName, loginResponseData?.FirstName);
        Assert.Equal(registerDto.LastName, loginResponseData?.LastName);

        var token = new JwtSecurityTokenHandler().ReadJwtToken(loginResponseData!.Token);
        var expectedUtcExpiry = DateTime.UtcNow.AddMinutes(15);
        Assert.InRange(token.ValidTo, expectedUtcExpiry.AddMinutes(-2), expectedUtcExpiry.AddMinutes(2));
    }

    [Fact]
    public async Task Login_WrongEmail_ShouldReturnUnauthorized()
    {
        var loginUri = "api/v1/Account/Login";
        var loginDto = new Login
        {
            Email = "nonexistent-user@test.ee",
            Password = "Test1234"
        };

        var loginResponse = await _client.PostAsJsonAsync(loginUri, loginDto);

        Assert.Equal(HttpStatusCode.Unauthorized, loginResponse.StatusCode);
    }

    [Fact]
    public async Task Login_WrongPassword_ShouldReturnUnauthorized()
    {
        var registerDto = new Register
        {
            Email = "wrongpw@test.ee",
            Password = "Test1234",
            PasswordConfirmation = "Test1234",
            FirstName = "Test",
            LastName = "User"
        };
        var registerResponse = await _client.PostAsJsonAsync("api/v1/Account/Register", registerDto);
        registerResponse.EnsureSuccessStatusCode();

        var loginResponse = await _client.PostAsJsonAsync("api/v1/Account/Login", new Login
        {
            Email = "wrongpw@test.ee",
            Password = "WrongPassword99"
        });

        Assert.Equal(HttpStatusCode.Unauthorized, loginResponse.StatusCode);
    }

    [Fact]
    public async Task Login_RepeatedFailedAttempts_ShouldLockOutAccount()
    {
        var email = $"lockout-{Guid.NewGuid()}@test.ee";
        var registerResponse = await _client.PostAsJsonAsync("api/v1/Account/Register", new Register
        {
            Email = email,
            Password = "Test1234",
            PasswordConfirmation = "Test1234",
            FirstName = "Lockout",
            LastName = "User"
        });
        registerResponse.EnsureSuccessStatusCode();

        HttpResponseMessage? lastResponse = null;
        for (var i = 0; i < 5; i++)
        {
            lastResponse = await _client.PostAsJsonAsync("api/v1/Account/Login", new Login
            {
                Email = email,
                Password = "WrongPassword99"
            });
        }

        Assert.NotNull(lastResponse);
        Assert.Equal(HttpStatusCode.Locked, lastResponse!.StatusCode);
    }

    [Fact]
    public async Task Login_ExceedingRateLimit_ShouldReturnTooManyRequests()
    {
        using var rateLimitedClient = _factory
            .WithWebHostBuilder(builder =>
            {
                builder.UseSetting("test_database_name", Guid.NewGuid().ToString());
                builder.UseSetting("RateLimiting:Enabled", "true");
                builder.UseSetting("RateLimiting:AuthPermitLimit", "2");
                builder.UseSetting("RateLimiting:AuthWindowSeconds", "60");
            })
            .CreateClient(new WebApplicationFactoryClientOptions
            {
                AllowAutoRedirect = false
            });

        var payload = new Login
        {
            Email = "ratelimit@test.ee",
            Password = "WrongPassword99"
        };

        var r1 = await rateLimitedClient.PostAsJsonAsync("api/v1/Account/Login", payload);
        var r2 = await rateLimitedClient.PostAsJsonAsync("api/v1/Account/Login", payload);
        var r3 = await rateLimitedClient.PostAsJsonAsync("api/v1/Account/Login", payload);

        Assert.Equal(HttpStatusCode.Unauthorized, r1.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, r2.StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, r3.StatusCode);
    }
    #endregion
}
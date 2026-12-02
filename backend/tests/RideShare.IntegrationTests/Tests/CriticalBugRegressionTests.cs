using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using RideShare.Application.DTOs.Ad;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Identity;
using RideShare.Application.DTOs.Location;
using RideShare.Application.DTOs.TransportOffer;
using RideShare.Application.DTOs.Vehicle;
using RideShare.Domain.Entities;
using RideShare.Infrastructure.Persistence;
using RideShare.IntegrationTests.Factories;
using RideShare.IntegrationTests.Helpers;
using Xunit;

namespace RideShare.IntegrationTests.Tests;

public class CriticalBugRegressionTests :
    IClassFixture<LocationWebApplicationFactory<Program>>,
    IClassFixture<TransportOfferWebApplicationFactory<Program>>,
    IClassFixture<TransportNeedWebApplicationFactory<Program>>
{
    private readonly LocationWebApplicationFactory<Program> _locationFactory;
    private readonly TransportOfferWebApplicationFactory<Program> _offerFactory;
    private readonly TransportNeedWebApplicationFactory<Program> _needFactory;

    public CriticalBugRegressionTests(
        LocationWebApplicationFactory<Program> locationFactory,
        TransportOfferWebApplicationFactory<Program> offerFactory,
        TransportNeedWebApplicationFactory<Program> needFactory)
    {
        _locationFactory = locationFactory;
        _offerFactory = offerFactory;
        _needFactory = needFactory;
    }

    [Fact]
    public async Task SoftDelete_DeleteLocation_ShouldHideEntityFromSubsequentQueries()
    {
        using var client = _locationFactory
            .WithWebHostBuilder(b => b.UseSetting("test_database_name", Guid.NewGuid().ToString()))
            .CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        // Register a fresh user
        var registerResp = await client.PostAsJsonAsync("api/v1/Account/Register", new Register
        {
            Email = $"softdelete-{Guid.NewGuid()}@test.ee",
            Password = "Test1234",
            PasswordConfirmation = "Test1234",
            Firstname = "Soft",
            Lastname = "Delete"
        });
        registerResp.EnsureSuccessStatusCode();
        var jwt = await registerResp.GetResultAsync<JwtResponse>();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", jwt.Token);

        // Create a location
        var createResp = await client.PostAsJsonAsync("api/v1/Locations", new CreateUpdateLocationModel
        {
            Country = "Eesti",
            Province = "Harjumaa",
            City = "Tallinn",
            Address = "SoftDelete St 1"
        });
        createResp.EnsureSuccessStatusCode();
        var created = await createResp.GetResultAsync<CreateUpdateLocationModel>();

        // Delete the location (also verifies BaseRepository.Remove guard with default userId)
        var deleteResp = await client.DeleteAsync($"api/v1/Locations/{created.Id}");
        Assert.Equal(HttpStatusCode.NoContent, deleteResp.StatusCode);

        // Soft-deleted entity must no longer be returned by GET
        var getResp = await client.GetAsync($"api/v1/Locations/{created.Id}");
        Assert.Equal(HttpStatusCode.NotFound, getResp.StatusCode);
    }

    [Fact]
    public async Task TransportNeeds_GetById_Anonymous_ShouldNotReturn500()
    {
        using var client = _needFactory
            .WithWebHostBuilder(b => b.UseSetting("test_database_name", Guid.NewGuid().ToString()))
            .CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var notFoundResp = await client.GetAsync($"api/v1/TransportNeeds/{Guid.NewGuid()}");
        Assert.Equal(HttpStatusCode.NotFound, notFoundResp.StatusCode);
    }

    [Fact]
    public async Task TransportOffers_GetAll_Anonymous_ShouldSetUserCanViewFalse()
    {
        var dbName = Guid.NewGuid().ToString();
        using var factory = _offerFactory.WithWebHostBuilder(b => b.UseSetting("test_database_name", dbName));
        using var authClient = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var anonClient = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        // Register & create a TransportOffer
        var registerResp = await authClient.PostAsJsonAsync("api/v1/Account/Register", new Register
        {
            Email = $"offer-{Guid.NewGuid()}@test.ee",
            Password = "Test1234",
            PasswordConfirmation = "Test1234",
            Firstname = "Offer",
            Lastname = "Owner"
        });
        registerResp.EnsureSuccessStatusCode();
        var jwt = await registerResp.GetResultAsync<JwtResponse>();
        authClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", jwt.Token);

        var createResp = await authClient.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            AvailableSeatCount = 3,
            Price = 15,
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(1),
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Start 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Dest 1" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Audi", Model = "A4", Number = "123ABC" }
        });
        createResp.EnsureSuccessStatusCode();

        // Anonymous GET must return the offer with UserCanView == false
        var resp = await anonClient.GetAsync("api/v1/TransportOffers");
        resp.EnsureSuccessStatusCode();

        var paged = await resp.GetResultAsync<PagedResult<TransportAdListModel>>();
        Assert.NotNull(paged);
        Assert.NotEmpty(paged.Items);
        Assert.All(paged.Items, item => Assert.False(item.UserCanView));
    }

    [Fact]
    public void EfModel_QuestionAnswer_ShouldConfigureQuestionAndAnswerMaxLengths()
    {
        using var factory = _locationFactory.WithWebHostBuilder(b =>
            b.UseSetting("test_database_name", Guid.NewGuid().ToString()));
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var entityType = db.Model.FindEntityType(typeof(QuestionAnswer));
        Assert.NotNull(entityType);

        var questionProp = entityType!.FindProperty(nameof(QuestionAnswer.Question));
        var answerProp = entityType.FindProperty(nameof(QuestionAnswer.Answer));

        Assert.Equal(512, questionProp?.GetMaxLength());
        Assert.Equal(2048, answerProp?.GetMaxLength());
    }
}
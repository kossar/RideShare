using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using RideShare.Application.DTOs.Ad;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Identity;
using RideShare.Application.DTOs.Location;
using RideShare.Application.DTOs.Review;
using RideShare.Application.DTOs.Transport;
using RideShare.Application.DTOs.TransportNeed;
using RideShare.Application.DTOs.TransportOffer;
using RideShare.Application.DTOs.Vehicle;
using RideShare.Domain.Entities;
using RideShare.Domain.Enums;
using RideShare.Infrastructure.Persistence;
using RideShare.Infrastructure.Repositories;
using RideShare.IntegrationTests.Factories;
using RideShare.IntegrationTests.Helpers;
using Xunit;

namespace RideShare.IntegrationTests.Tests;

public class AdListQueryProjectionTests : IClassFixture<RideShareWebApplicationFactory>
{
    private readonly RideShareWebApplicationFactory _factory;

    public AdListQueryProjectionTests(RideShareWebApplicationFactory factory)
    {
        _factory = factory;
    }

    private static AppDbContext CreateNpgsqlModelContext()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql("Host=localhost;Database=rideshare_sql_check")
            .ConfigureWarnings(w => w.Throw(
                RelationalEventId.MultipleCollectionIncludeWarning,
                CoreEventId.PossibleUnintendedCollectionNavigationNullComparisonWarning))
            .Options;

        return new AppDbContext(options);
    }

    private sealed class ThrowOnEfQueryWarningsConfiguration : IDbContextOptionsConfiguration<AppDbContext>
    {
        public void Configure(IServiceProvider applicationServiceProvider, DbContextOptionsBuilder optionsBuilder)
        {
            optionsBuilder.ConfigureWarnings(w => w.Throw(
                RelationalEventId.MultipleCollectionIncludeWarning,
                CoreEventId.PossibleUnintendedCollectionNavigationNullComparisonWarning));
        }
    }

    private static void AssertCleanOfferListSql(string sql)
    {
        sql.Should().NotContain("LEFT JOIN \"Transports\"",
            "RemainingSeatCount should use a correlated scalar subquery without joining Transports");
        sql.Should().NotContain("LEFT JOIN \"Reviews\"",
            "Poster review metrics should use correlated scalar subqueries without joining Reviews");
        sql.Should().NotContain("\"CancellationReason\"",
            "ToListModel should not over-fetch Transports.CancellationReason");
        sql.Should().NotContain("\"Comment\"",
            "ToListModel should not over-fetch Reviews.Comment");
        sql.Should().NotContain("\"Number\"",
            "ToListModel must not expose Vehicle.Number license plate");
        sql.Should().NotContain("\"Email\"",
            "ToListModel must not expose poster Email PII");
        sql.Should().NotContain("\"PhoneNumber\"",
            "ToListModel must not expose poster PhoneNumber PII");
        sql.Should().NotContain("\"LastName\"",
            "ToListModel must not expose poster LastName PII");

        var stopJoinCount = Regex.Count(sql, "\"TransportOfferStops\"");
        stopJoinCount.Should().Be(1, "StopLocations should be projected in a single filtered subquery without an extra table join");
        var stopAliasMatch = Regex.Match(sql, @"FROM ""TransportOfferStops"" AS (\w+)");
        stopAliasMatch.Success.Should().BeTrue();
        var stopAlias = stopAliasMatch.Groups[1].Value;
        sql.Should().NotContain($"{stopAlias}.\"Address\"",
            "ToListModel should not fetch raw TransportOfferStops.Address");
        sql.Should().Contain("NULL AS \"Address\"",
            "ToListModel should project NULL AS \"Address\" for StopLocationModel.Address");
    }

    private static void AssertCleanNeedListSql(string sql)
    {
        sql.Should().NotContain("LEFT JOIN \"Reviews\"",
            "Poster review metrics should use correlated scalar subqueries without joining Reviews");
        sql.Should().NotContain("\"Comment\"",
            "ToListModel should not over-fetch Reviews.Comment");
        sql.Should().NotContain("\"Email\"",
            "ToListModel must not expose poster Email PII");
        sql.Should().NotContain("\"PhoneNumber\"",
            "ToListModel must not expose poster PhoneNumber PII");
        sql.Should().NotContain("\"LastName\"",
            "ToListModel must not expose poster LastName PII");
    }

    [Fact]
    public void TransportOfferRepository_ListAndLatestQueries_AvoidCartesianJoinsOverfetchAndMultipleCollectionIncludeWarning()
    {
        using var db = CreateNpgsqlModelContext();
        var repo = new TransportOfferRepository(db);
        var now = DateTime.UtcNow;
        var nowOffset = DateTimeOffset.UtcNow;
        var userId = Guid.NewGuid();

        var latestSql = repo.BuildLatestActiveAdsQuery(20, userId, now, nowOffset).ToQueryString();
        AssertCleanOfferListSql(latestSql);

        var pagedPublicSql = repo.BuildActiveAdsOrderedQuery(null, null, now, nowOffset)
            .Skip(0)
            .Take(20)
            .Select(TransportOfferRepository.ToListModel(canView: true))
            .ToQueryString();
        AssertCleanOfferListSql(pagedPublicSql);

        var pagedUserSql = repo.BuildUserAdsOrderedQuery(userId, "all", now)
            .Skip(0)
            .Take(20)
            .Select(TransportOfferRepository.ToListModel(canView: true))
            .ToQueryString();
        AssertCleanOfferListSql(pagedUserSql);
    }

    [Fact]
    public void TransportNeedRepository_ListAndLatestQueries_AvoidCartesianJoinsOverfetchAndMultipleCollectionIncludeWarning()
    {
        using var db = CreateNpgsqlModelContext();
        var repo = new TransportNeedRepository(db);
        var now = DateTime.UtcNow;
        var nowOffset = DateTimeOffset.UtcNow;
        var userId = Guid.NewGuid();

        var latestSql = repo.BuildLatestActiveAdsQuery(20, userId, now, nowOffset).ToQueryString();
        AssertCleanNeedListSql(latestSql);

        var pagedPublicSql = repo.BuildActiveAdsOrderedQuery(null, null, now, nowOffset)
            .Skip(0)
            .Take(20)
            .Select(TransportNeedRepository.ToListModel(canView: true))
            .ToQueryString();
        AssertCleanNeedListSql(pagedPublicSql);

        var pagedUserSql = repo.BuildUserAdsOrderedQuery(userId, "all", now)
            .Skip(0)
            .Take(20)
            .Select(TransportNeedRepository.ToListModel(canView: true))
            .ToQueryString();
        AssertCleanNeedListSql(pagedUserSql);
    }

    [Fact]
    public void MultiStopOfferCorridorRescuedAndSegmentMetadataQueries_AvoidCartesianJoinsAndNullWarnings()
    {
        using var db = CreateNpgsqlModelContext();
        var offerRepo = new TransportOfferRepository(db);
        var needRepo = new TransportNeedRepository(db);
        var transportRepo = new TransportRepository(db);
        var now = DateTime.UtcNow;
        var nowOffset = DateTimeOffset.UtcNow;
        var userId = Guid.NewGuid();
        var corridorFilter = new AdFilterParams
        {
            OriginCity = "Tallinn",
            DestinationCity = "Tartu",
            OriginLat = 59.437,
            OriginLng = 24.7536,
            DestLat = 58.378,
            DestLng = 26.729,
            MinRating = 3.5,
            MinSeats = 1
        };

        var corridorOrdered = offerRepo.BuildActiveAdsOrderedQuery(
            null,
            corridorFilter,
            now,
            nowOffset,
            userId,
            excludeUserId: null,
            allowMultiStopLegCheck: true);
        var (minLat, maxLat, minLon, maxLon) = TransportAdQueryHelper.GetSearchBoundingBox(corridorFilter);
        var corridorSql = TransportOfferRepository
            .BuildCorridorCandidatesQuery(corridorOrdered, minLat, maxLat, minLon, maxLon)
            .ToQueryString();
        corridorSql.Should().Contain("\"TransportOfferStops\"");
        corridorSql.Should().NotContain("LEFT JOIN \"Transports\"");

        var cityFilter = new AdFilterParams
        {
            OriginCity = "Tallinn",
            DestinationCity = "Tartu",
            MinRating = 3.5,
            MinSeats = 2,
            MaxPrice = 10m
        };
        var rescuedSql = offerRepo
            .BuildRescuedMultiStopCandidatesQuery(null, cityFilter, now, nowOffset, userId, excludeUserId: null, minSeats: 2)
            .ToQueryString();
        rescuedSql.Should().Contain("\"TransportOfferStops\"");
        rescuedSql.Should().NotContain("LEFT JOIN \"Transports\"");

        var needFilteredSql = needRepo
            .BuildActiveAdsOrderedQuery(null, cityFilter, now, nowOffset, userId, excludeUserId: null)
            .Select(TransportNeedRepository.ToListModel(canView: true))
            .ToQueryString();
        AssertCleanNeedListSql(needFilteredSql);

        var segmentOfferSql = transportRepo
            .BuildSegmentMetadataOfferQuery([Guid.NewGuid(), Guid.NewGuid()])
            .ToQueryString();
        segmentOfferSql.Should().Contain("\"TransportOfferStops\"");
        segmentOfferSql.Should().NotContain("LEFT JOIN \"Transports\"");

        var timeWindowFilter = new AdFilterParams
        {
            DepartureWindows = ["Morning", "Evening"],
            UtcOffsetMinutes = 120
        };
        var offerTimeWindowSql = offerRepo
            .BuildActiveAdsOrderedQuery(null, timeWindowFilter, now, nowOffset, userId, excludeUserId: null)
            .Select(TransportOfferRepository.ToListModel(canView: true))
            .ToQueryString();
        AssertCleanOfferListSql(offerTimeWindowSql);
        offerTimeWindowSql.Should().Contain("AT TIME ZONE 'UTC'");

        var needTimeWindowSql = needRepo
            .BuildActiveAdsOrderedQuery(null, timeWindowFilter, now, nowOffset, userId, excludeUserId: null)
            .Select(TransportNeedRepository.ToListModel(canView: true))
            .ToQueryString();
        AssertCleanNeedListSql(needTimeWindowSql);
        needTimeWindowSql.Should().Contain("AT TIME ZONE 'UTC'");
    }

    [Fact]
    public async Task PublicOfferListingCorridorScheduleAndTripShareEndpoints_ExecuteWithoutEfCollectionOrNullWarnings()
    {
        using var strictFactory = _factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("test_database_name", $"strict_ef_warnings_{Guid.NewGuid():N}");
            builder.ConfigureServices(services =>
            {
                services.AddSingleton<IDbContextOptionsConfiguration<AppDbContext>>(
                    new ThrowOnEfQueryWarningsConfiguration());
            });
        });

        using var driverClient = strictFactory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var passenger1Client = strictFactory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var passenger2Client = strictFactory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var anonClient = strictFactory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var driverReg = await RegisterUserAsync(strictFactory, driverClient, $"efwarn-drv-{Guid.NewGuid():N}@rideshare.ee", "Marek", "Magi");
        var p1Reg = await RegisterUserAsync(strictFactory, passenger1Client, $"efwarn-p1-{Guid.NewGuid():N}@rideshare.ee", "Kati", "Kask");
        var p2Reg = await RegisterUserAsync(strictFactory, passenger2Client, $"efwarn-p2-{Guid.NewGuid():N}@rideshare.ee", "Jaan", "Jogi");

        driverClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", driverReg.Token);
        passenger1Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", p1Reg.Token);
        passenger2Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", p2Reg.Token);

        // Multi-stop offer: 2 seats total, 2 intermediate stops (Tallinn -> Paide -> Põltsamaa -> Tartu).
        // Two non-overlapping 1-seat bookings leave leg (Põltsamaa -> Tartu) with 2 seats while global sum = 0,
        // exercising FindRescuedMultiStopOfferIdsAsync on GET /api/v1/TransportOffers.
        var offerResp = await driverClient.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1", Latitude = 59.4370, Longitude = 24.7536 },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Raekoja 1", Latitude = 58.3780, Longitude = 26.7290 },
            StopLocations = new List<StopLocationModel>
            {
                new() { OrderIndex = 0, City = "Paide", Address = "Keskväljak 5", Latitude = 58.8856, Longitude = 25.5572, EstimatedOffsetMinutes = 55 },
                new() { OrderIndex = 1, City = "Põltsamaa", Address = "Lossi 1", Latitude = 58.6525, Longitude = 25.9706, EstimatedOffsetMinutes = 90 }
            },
            Vehicle = new CreateUpdateVehicleModel { Make = "Volvo", Model = "V60", Number = "123ABC" },
            AvailableSeatCount = 2,
            Price = 18m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(3)
        });
        offerResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var offer = (await offerResp.Content.ReadFromJsonAsync<TransportOfferModel>())!;
        var paideStopId = offer.StopLocations![0].Id!.Value;
        var poltsamaaStopId = offer.StopLocations![1].Id!.Value;

        var leg1Resp = await passenger1Client.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{offer.Id}", new RequestForOfferRequest
        {
            PersonCount = 1,
            Price = 8m,
            DropoffStopId = paideStopId
        });
        leg1Resp.StatusCode.Should().Be(HttpStatusCode.Created);
        var leg1 = (await leg1Resp.Content.ReadFromJsonAsync<TransportMatchModel>())!;
        (await driverClient.PostAsync($"api/v1/Transports/{leg1.Id}/accept", null)).StatusCode.Should().Be(HttpStatusCode.OK);

        var leg2Resp = await passenger2Client.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{offer.Id}", new RequestForOfferRequest
        {
            PersonCount = 1,
            Price = 8m,
            PickupStopId = paideStopId,
            DropoffStopId = poltsamaaStopId
        });
        leg2Resp.StatusCode.Should().Be(HttpStatusCode.Created);
        var leg2 = (await leg2Resp.Content.ReadFromJsonAsync<TransportMatchModel>())!;
        (await driverClient.PostAsync($"api/v1/Transports/{leg2.Id}/accept", null)).StatusCode.Should().Be(HttpStatusCode.OK);

        var needResp = await passenger1Client.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1", Latitude = 59.4370, Longitude = 24.7536 },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Raekoja 1", Latitude = 58.3780, Longitude = 26.7290 },
            PersonCount = 1,
            Price = 15m,
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(4)
        });
        needResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var need = (await needResp.Content.ReadFromJsonAsync<TransportNeedModel>())!;

        var shareResp = await passenger1Client.PostAsync($"api/v1/Transports/{leg1.Id}/share-link", null);
        shareResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var share = (await shareResp.Content.ReadFromJsonAsync<TripShareLinkModel>())!;

        // 1. Default public offer listing + rescued multi-stop offer with MinSeats=2 (Põltsamaa -> Tartu has 2 seats)
        var publicOffers = await anonClient.GetFromJsonAsync<PagedResult<TransportAdListModel>>("api/v1/TransportOffers?pageSize=50");
        publicOffers.Should().NotBeNull();
        publicOffers!.Items.Should().Contain(x => x.Id == offer.Id);

        var rescuedForMinSeats2 = await anonClient.GetFromJsonAsync<PagedResult<TransportAdListModel>>(
            "api/v1/TransportOffers?originCity=P%C3%B5ltsamaa&destinationCity=Tartu&minSeats=2&pageSize=50");
        rescuedForMinSeats2.Should().NotBeNull();
        rescuedForMinSeats2!.Items.Should().ContainSingle(x => x.Id == offer.Id);

        // 2. Corridor search on multi-stop offer
        var corridorOffers = await anonClient.GetFromJsonAsync<PagedResult<TransportAdListModel>>(
            "api/v1/TransportOffers?originLat=58.6525&originLng=25.9706&destLat=58.3780&destLng=26.7290&minSeats=2&pageSize=50");
        corridorOffers.Should().NotBeNull();
        corridorOffers!.Items.Should().ContainSingle(x => x.Id == offer.Id);

        // 3. Offer/Need details + filtered needs + schedule (segment metadata hydration) + public trip share
        (await anonClient.GetAsync($"api/v1/TransportOffers/{offer.Id}")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await anonClient.GetAsync("api/v1/TransportNeeds?minRating=1&pageSize=20")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await anonClient.GetAsync($"api/v1/TransportNeeds/{need.Id}")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await passenger1Client.GetAsync("api/v1/Transports/schedule")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await anonClient.GetAsync($"api/v1/TripShares/{Uri.EscapeDataString(share.Token)}")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task ListAndLatestEndpoints_PreserveExactStopLocationsRemainingSeatsAndReviewAggregates()
    {
        using var driverClient = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var passengerClient = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var reviewer2Client = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var anonClient = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var driverReg = await RegisterUserAsync(driverClient, $"proj-drv-{Guid.NewGuid():N}@rideshare.ee", "Marek", "Magi");
        var passengerReg = await RegisterUserAsync(passengerClient, $"proj-pas-{Guid.NewGuid():N}@rideshare.ee", "Kati", "Kask");
        var reviewer2Reg = await RegisterUserAsync(reviewer2Client, $"proj-rev-{Guid.NewGuid():N}@rideshare.ee", "Jaan", "Jogi");

        driverClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", driverReg.Token);
        passengerClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", passengerReg.Token);
        reviewer2Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", reviewer2Reg.Token);

        // Create a past completed match so passenger and reviewer2 can leave reviews on the driver,
        // and the driver can leave a review on the passenger.
        await SeedReviewAsync(driverClient, passengerClient, reviewer2Client);

        // Offer 1: has 2 active stops (with addresses that must be stripped in list DTO), 1 soft-deleted stop,
        // 1 accepted match for 2 seats, and 1 cancelled match for 1 seat (must not reduce RemainingSeatCount).
        var offerWithDetailsResp = await driverClient.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Raekoja 1" },
            StopLocations = new List<StopLocationModel>
            {
                new() { OrderIndex = 0, City = "Paide", Address = "Keskväljak 5", Latitude = 58.8856, Longitude = 25.5572, EstimatedOffsetMinutes = 55 },
                new() { OrderIndex = 1, City = "Põltsamaa", Address = "Lossi 1", Latitude = 58.6525, Longitude = 25.9706, EstimatedOffsetMinutes = 90 }
            },
            Vehicle = new CreateUpdateVehicleModel { Make = "Volvo", Model = "V60", Number = "123ABC" },
            AvailableSeatCount = 4,
            Price = 15m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(5)
        });
        offerWithDetailsResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var offerWithDetails = (await offerWithDetailsResp.Content.ReadFromJsonAsync<TransportOfferModel>())!;

        // Soft-delete an extra stop directly in DB to ensure deleted stops are filtered out.
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var deletedStop = new TransportOfferStop
            {
                TransportOfferId = offerWithDetails.Id,
                OrderIndex = 2,
                City = "DeletedStop",
                Address = "Secret 99"
            };
            deletedStop.SoftDelete(DateTime.UtcNow);
            db.TransportOfferStops.Add(deletedStop);
            await db.SaveChangesAsync();
        }

        var acceptedMatchResp = await passengerClient.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{offerWithDetails.Id}", new RequestForOfferRequest
        {
            PersonCount = 2,
            Price = 15m
        });
        acceptedMatchResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var acceptedMatch = (await acceptedMatchResp.Content.ReadFromJsonAsync<TransportMatchModel>())!;
        (await driverClient.PostAsync($"api/v1/Transports/{acceptedMatch.Id}/accept", null)).StatusCode.Should().Be(HttpStatusCode.OK);

        var cancelledMatchResp = await reviewer2Client.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{offerWithDetails.Id}", new RequestForOfferRequest
        {
            PersonCount = 1,
            Price = 15m
        });
        cancelledMatchResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var cancelledMatch = (await cancelledMatchResp.Content.ReadFromJsonAsync<TransportMatchModel>())!;
        (await reviewer2Client.PostAsJsonAsync($"api/v1/Transports/{cancelledMatch.Id}/cancel", new CancelTransportRequest
        {
            Reason = "Plans changed"
        })).StatusCode.Should().Be(HttpStatusCode.OK);

        // Offer 2: clean offer by a poster with zero stops, zero matches, and zero reviews.
        using var freshDriverClient = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var freshDriverReg = await RegisterUserAsync(freshDriverClient, $"proj-fresh-{Guid.NewGuid():N}@rideshare.ee", "Anna", "Aas");
        freshDriverClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", freshDriverReg.Token);

        var cleanOfferResp = await freshDriverClient.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Pärnu", Address = "Rüütli 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Skoda", Model = "Octavia", Number = "456DEF" },
            AvailableSeatCount = 3,
            Price = 12m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(6)
        });
        cleanOfferResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var cleanOffer = (await cleanOfferResp.Content.ReadFromJsonAsync<TransportOfferModel>())!;

        // Need 1: posted by passenger (has 1 active review rating 4 + 1 soft-deleted review rating 1).
        var reviewedNeedResp = await passengerClient.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Narva", Address = "Pushkini 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            PersonCount = 2,
            Price = 20m,
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(5)
        });
        reviewedNeedResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var reviewedNeed = (await reviewedNeedResp.Content.ReadFromJsonAsync<TransportNeedModel>())!;

        // Need 2: posted by fresh driver with 0 reviews.
        var unreviewedNeedResp = await freshDriverClient.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Viljandi", Address = "Lossi 2" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Riia 4" },
            PersonCount = 1,
            Price = 9m,
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(6)
        });
        unreviewedNeedResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var unreviewedNeed = (await unreviewedNeedResp.Content.ReadFromJsonAsync<TransportNeedModel>())!;

        // Verify GET /api/v1/Transports/Latest
        var latest = (await anonClient.GetFromJsonAsync<List<TransportAdListModel>>("api/v1/Transports/Latest?count=50"))!;
        AssertOfferProjection(latest.Single(x => x.Id == offerWithDetails.Id));
        AssertCleanOfferProjection(latest.Single(x => x.Id == cleanOffer.Id));
        AssertReviewedNeedProjection(latest.Single(x => x.Id == reviewedNeed.Id));
        AssertUnreviewedNeedProjection(latest.Single(x => x.Id == unreviewedNeed.Id));

        // Verify GET /api/v1/TransportOffers & /mine
        var offersPage = (await anonClient.GetFromJsonAsync<PagedResult<TransportAdListModel>>("api/v1/TransportOffers?pageSize=50"))!;
        AssertOfferProjection(offersPage.Items.Single(x => x.Id == offerWithDetails.Id));
        AssertCleanOfferProjection(offersPage.Items.Single(x => x.Id == cleanOffer.Id));

        var myOffers = (await driverClient.GetFromJsonAsync<PagedResult<TransportAdListModel>>("api/v1/TransportOffers/mine?pageSize=50"))!;
        AssertOfferProjection(myOffers.Items.Single(x => x.Id == offerWithDetails.Id));

        // Verify GET /api/v1/TransportNeeds & /mine
        var needsPage = (await anonClient.GetFromJsonAsync<PagedResult<TransportAdListModel>>("api/v1/TransportNeeds?pageSize=50"))!;
        AssertReviewedNeedProjection(needsPage.Items.Single(x => x.Id == reviewedNeed.Id));
        AssertUnreviewedNeedProjection(needsPage.Items.Single(x => x.Id == unreviewedNeed.Id));

        var myNeeds = (await passengerClient.GetFromJsonAsync<PagedResult<TransportAdListModel>>("api/v1/TransportNeeds/mine?pageSize=50"))!;
        AssertReviewedNeedProjection(myNeeds.Items.Single(x => x.Id == reviewedNeed.Id));
    }

    private static void AssertOfferProjection(TransportAdListModel dto)
    {
        dto.IsTransportNeed.Should().BeFalse();
        dto.PersonSeatCount.Should().Be(4);
        dto.RemainingSeatCount.Should().Be(2);
        dto.PosterFirstName.Should().Be("Marek");
        dto.VehicleMake.Should().Be("Volvo");
        dto.VehicleModel.Should().Be("V60");
        dto.PosterReviewCount.Should().Be(2);
        dto.PosterAverageRating.Should().Be(4.5);
        dto.StopLocations.Should().NotBeNull();
        var stops = dto.StopLocations!;
        stops.Should().HaveCount(2);
        stops.Select(s => s.City).Should().ContainInOrder("Paide", "Põltsamaa");
        stops.Should().AllSatisfy(s => s.Address.Should().BeNull());
        stops[0].EstimatedOffsetMinutes.Should().Be(55);
        stops[1].EstimatedOffsetMinutes.Should().Be(90);
    }

    private static void AssertCleanOfferProjection(TransportAdListModel dto)
    {
        dto.IsTransportNeed.Should().BeFalse();
        dto.PersonSeatCount.Should().Be(3);
        dto.RemainingSeatCount.Should().Be(3);
        dto.PosterFirstName.Should().Be("Anna");
        dto.VehicleMake.Should().Be("Skoda");
        dto.VehicleModel.Should().Be("Octavia");
        dto.PosterReviewCount.Should().Be(0);
        dto.PosterAverageRating.Should().BeNull();
        dto.StopLocations.Should().NotBeNull();
        dto.StopLocations!.Should().BeEmpty();
    }

    private static void AssertReviewedNeedProjection(TransportAdListModel dto)
    {
        dto.IsTransportNeed.Should().BeTrue();
        dto.PersonSeatCount.Should().Be(2);
        dto.PosterFirstName.Should().Be("Kati");
        dto.VehicleMake.Should().BeNull();
        dto.VehicleModel.Should().BeNull();
        dto.PosterReviewCount.Should().Be(1);
        dto.PosterAverageRating.Should().Be(4.0);
    }

    private static void AssertUnreviewedNeedProjection(TransportAdListModel dto)
    {
        dto.IsTransportNeed.Should().BeTrue();
        dto.PersonSeatCount.Should().Be(1);
        dto.PosterReviewCount.Should().Be(0);
        dto.PosterAverageRating.Should().BeNull();
    }

    private async Task SeedReviewAsync(
        HttpClient driverClient,
        HttpClient passengerClient,
        HttpClient reviewer2Client)
    {
        var offerResp = await driverClient.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Raekoja 1" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Volvo", Model = "V60", Number = "987XYZ" },
            AvailableSeatCount = 4,
            Price = 10m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = DateTime.UtcNow.AddHours(3)
        });
        offerResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var offer = (await offerResp.Content.ReadFromJsonAsync<TransportOfferModel>())!;

        var match1 = (await (await passengerClient.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{offer.Id}", new RequestForOfferRequest
        {
            PersonCount = 1,
            Price = 10m
        })).Content.ReadFromJsonAsync<TransportMatchModel>())!;
        (await driverClient.PostAsync($"api/v1/Transports/{match1.Id}/accept", null)).StatusCode.Should().Be(HttpStatusCode.OK);

        var match2 = (await (await reviewer2Client.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{offer.Id}", new RequestForOfferRequest
        {
            PersonCount = 1,
            Price = 10m
        })).Content.ReadFromJsonAsync<TransportMatchModel>())!;
        (await driverClient.PostAsync($"api/v1/Transports/{match2.Id}/accept", null)).StatusCode.Should().Be(HttpStatusCode.OK);

        // Move ride to the past and mark completed so reviews are allowed.
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var entity = await db.TransportOffer.SingleAsync(o => o.Id == offer.Id);
            entity.StartAt = DateTime.UtcNow.AddHours(-4);
            var t1 = await db.Transports.SingleAsync(t => t.Id == match1.Id);
            var t2 = await db.Transports.SingleAsync(t => t.Id == match2.Id);
            t1.Complete();
            t2.Complete();
            await db.SaveChangesAsync();
        }

        // Driver gets ratings 5 and 4 (avg 4.5); passenger gets rating 4.
        (await passengerClient.PostAsJsonAsync("api/v1/Reviews", new CreateReviewRequest
        {
            TransportId = match1.Id,
            Rating = 5,
            Comment = "Great ride, very punctual!"
        })).StatusCode.Should().Be(HttpStatusCode.Created);

        (await reviewer2Client.PostAsJsonAsync("api/v1/Reviews", new CreateReviewRequest
        {
            TransportId = match2.Id,
            Rating = 4,
            Comment = "Smooth trip."
        })).StatusCode.Should().Be(HttpStatusCode.Created);

        (await driverClient.PostAsJsonAsync("api/v1/Reviews", new CreateReviewRequest
        {
            TransportId = match1.Id,
            Rating = 4,
            Comment = "Friendly passenger."
        })).StatusCode.Should().Be(HttpStatusCode.Created);

        // Driver also reviews match2 so reviewer2Client's review of driver is revealed under double-blind rules
        (await driverClient.PostAsJsonAsync("api/v1/Reviews", new CreateReviewRequest
        {
            TransportId = match2.Id,
            Rating = 5,
            Comment = "Polite passenger."
        })).StatusCode.Should().Be(HttpStatusCode.Created);

        // Add soft-deleted reviews to verify deleted reviews are excluded from count and average.
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var driverId = offer.UserId;
            var passengerId = match1.SubmitterUserId;
            var reviewer2Id = match2.SubmitterUserId;

            var deletedDriverReview = new Review
            {
                ReviewerId = reviewer2Id,
                RevieweeId = driverId,
                TransportId = match2.Id,
                Rating = 1,
                Comment = "Deleted driver review"
            };
            deletedDriverReview.SoftDelete(DateTime.UtcNow);
            db.Reviews.Add(deletedDriverReview);

            var deletedPassengerReview = new Review
            {
                ReviewerId = driverId,
                RevieweeId = passengerId,
                TransportId = match1.Id,
                Rating = 1,
                Comment = "Deleted passenger review"
            };
            deletedPassengerReview.SoftDelete(DateTime.UtcNow);
            db.Reviews.Add(deletedPassengerReview);
            await db.SaveChangesAsync();
        }
    }

    private Task<JwtResponse> RegisterUserAsync(
        HttpClient client,
        string email,
        string firstName,
        string lastName) =>
        RegisterUserAsync(_factory, client, email, firstName, lastName);

    private static async Task<JwtResponse> RegisterUserAsync(
        WebApplicationFactory<Program> factory,
        HttpClient client,
        string email,
        string firstName,
        string lastName)
    {
        var resp = await client.PostAsJsonAsync("api/v1/Account/Register", new Register
        {
            Email = email,
            Password = "Password1!",
            PasswordConfirmation = "Password1!",
            FirstName = firstName,
            LastName = lastName
        });
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        await factory.ConfirmUserEmailAsync(email);
        return (await resp.Content.ReadFromJsonAsync<JwtResponse>())!;
    }
}
using System.Data.Common;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using RideShare.Application.DTOs.Ad;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Identity;
using RideShare.Application.DTOs.Location;
using RideShare.Application.DTOs.TransportOffer;
using RideShare.Application.DTOs.Vehicle;
using RideShare.Domain.Entities;
using RideShare.Domain.Enums;
using RideShare.Domain.Identity;
using RideShare.Infrastructure.Persistence;
using RideShare.Infrastructure.Repositories;
using RideShare.IntegrationTests.Factories;
using Xunit;

namespace RideShare.IntegrationTests.Tests;

public class UserReliabilityQueryTests : IClassFixture<RideShareWebApplicationFactory>
{
    private readonly RideShareWebApplicationFactory _factory;

    public UserReliabilityQueryTests(RideShareWebApplicationFactory factory)
    {
        _factory = factory;
    }

    private static AppDbContext CreateNpgsqlModelContext()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql("Host=localhost;Database=rideshare_sql_check")
            .ConfigureWarnings(w => w.Throw(RelationalEventId.MultipleCollectionIncludeWarning))
            .Options;

        return new AppDbContext(options);
    }

    [Fact]
    public void UserReliabilityQueryHelper_GeneratedNpgsqlQueries_UseSqlAggregationBoundedLimitsAndNoCrossTableOr()
    {
        using var db = CreateNpgsqlModelContext();
        var userIds = new[] { Guid.NewGuid(), Guid.NewGuid() };
        var singleUserId = userIds[0];
        var utcNow = new DateTime(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc);
        var rollingCutoff = utcNow.AddDays(-UserReliabilityQueryHelper.RollingCancellationDays);

        var driverCompletedSql = UserReliabilityQueryHelper
            .BuildDriverCompletedCountsQuery(db, userIds, utcNow)
            .ToQueryString();
        driverCompletedSql.Should().Contain("GROUP BY");
        driverCompletedSql.Should().NotContain("\"CancelledByUserId\"");
        driverCompletedSql.Should().NotContain(" OR \"TransportNeed\"");
        AssertNoUnrelatedTransportColumns(driverCompletedSql);

        var passengerCompletedSql = UserReliabilityQueryHelper
            .BuildPassengerCompletedCountsQuery(db, userIds, utcNow)
            .ToQueryString();
        passengerCompletedSql.Should().Contain("GROUP BY");
        passengerCompletedSql.Should().NotContain("\"CancelledByUserId\"");
        AssertNoUnrelatedTransportColumns(passengerCompletedSql);

        var cancellationSql = UserReliabilityQueryHelper
            .BuildCancellationCountsQuery(db, userIds, rollingCutoff)
            .ToQueryString();
        cancellationSql.Should().Contain("GROUP BY");
        cancellationSql.Should().Contain("\"CancelledByUserId\"");
        AssertNoUnrelatedTransportColumns(cancellationSql);

        var passengerNoShowSql = UserReliabilityQueryHelper
            .BuildPassengerNoShowCountsQuery(db, userIds)
            .ToQueryString();
        passengerNoShowSql.Should().Contain("GROUP BY");
        passengerNoShowSql.Should().Contain("\"Reports\"");
        passengerNoShowSql.Should().NotContain("\"CancelledByUserId\"");
        AssertNoUnrelatedTransportColumns(passengerNoShowSql);

        var driverNoShowSql = UserReliabilityQueryHelper
            .BuildDriverNoShowCountsQuery(db, userIds)
            .ToQueryString();
        driverNoShowSql.Should().Contain("GROUP BY");
        driverNoShowSql.Should().Contain("\"Reports\"");
        driverNoShowSql.Should().NotContain("\"CancelledByUserId\"");
        AssertNoUnrelatedTransportColumns(driverNoShowSql);

        var singleOfferLatencySql = UserReliabilityQueryHelper
            .BuildOfferOwnerResponseLatenciesForSingleUserQuery(db, singleUserId)
            .ToQueryString();
        singleOfferLatencySql.Should().Contain("LIMIT ");
        singleOfferLatencySql.Should().Contain("ORDER BY");
        singleOfferLatencySql.Should().NotContain("\"CancelledByUserId\"");
        AssertNoUnrelatedTransportColumns(singleOfferLatencySql);

        var singleNeedLatencySql = UserReliabilityQueryHelper
            .BuildNeedOwnerResponseLatenciesForSingleUserQuery(db, singleUserId)
            .ToQueryString();
        singleNeedLatencySql.Should().Contain("LIMIT ");
        singleNeedLatencySql.Should().Contain("ORDER BY");
        singleNeedLatencySql.Should().NotContain("\"CancelledByUserId\"");
        AssertNoUnrelatedTransportColumns(singleNeedLatencySql);

        var batchOfferLatencySql = UserReliabilityQueryHelper
            .BuildOfferOwnerResponseLatenciesQuery(db, userIds)
            .ToQueryString();
        batchOfferLatencySql.Should().Contain("ORDER BY");
        Regex.IsMatch(batchOfferLatencySql, @"(LIMIT |<= @__p_)").Should().BeTrue(
            "batch offer-owner response latency query must bound samples per user");
        batchOfferLatencySql.Should().NotContain("\"CancelledByUserId\"");
        AssertNoUnrelatedTransportColumns(batchOfferLatencySql);

        var batchNeedLatencySql = UserReliabilityQueryHelper
            .BuildNeedOwnerResponseLatenciesQuery(db, userIds)
            .ToQueryString();
        batchNeedLatencySql.Should().Contain("ORDER BY");
        Regex.IsMatch(batchNeedLatencySql, @"(LIMIT |<= @__p_)").Should().BeTrue(
            "batch need-owner response latency query must bound samples per user");
        batchNeedLatencySql.Should().NotContain("\"CancelledByUserId\"");
        AssertNoUnrelatedTransportColumns(batchNeedLatencySql);

        var ratingSplitSql = UserRatingQueryHelper
            .BuildRoleSplitStatsQuery(db, userIds)
            .ToQueryString();
        ratingSplitSql.Should().Contain("GROUP BY");
        ratingSplitSql.Should().NotContain("\"Comment\"");
    }

    private static void AssertNoUnrelatedTransportColumns(string sql)
    {
        sql.Should().NotContain("\"CancellationReason\"");
        sql.Should().NotContain("\"NoShowReason\"");
        sql.Should().NotContain("\"ReviewRemindersClaimedUntilUtc\"");
    }

    [Fact]
    public async Task GetMetricsForUsersAsync_HandlesDisputedNoShowsSelfMatchDeduplicationAndBothDeciderRoles()
    {
        using var factory = _factory.WithWebHostBuilder(b =>
            b.UseSetting("test_database_name", Guid.NewGuid().ToString()));

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var userA = CreateTestUser("usera");
        var userB = CreateTestUser("userb");
        var userZero = CreateTestUser("userzero");
        db.Users.AddRange(userA, userB, userZero);

        var startLoc = CreateTestLocation(userA.Id, "Tallinn");
        var destLoc = CreateTestLocation(userA.Id, "Tartu");
        var vehicleA = CreateTestVehicle(userA.Id);
        var vehicleB = CreateTestVehicle(userB.Id);
        db.Location.AddRange(startLoc, destLoc);
        db.Vehicle.AddRange(vehicleA, vehicleB);

        var utcNow = DateTime.UtcNow;

        // 1. Self-match completed ride for userA: counts as 1 DriverCompleted and 1 PassengerCompleted,
        //    but only 1 in completion rate numerator/denominator (deduplicated).
        var selfNeed = CreateNeed(userA.Id, startLoc.Id, destLoc.Id, utcNow.AddDays(-5), isAd: false);
        var selfOffer = CreateOffer(userA.Id, startLoc.Id, destLoc.Id, vehicleA.Id, utcNow.AddDays(-5), isAd: true);
        db.TransportNeed.Add(selfNeed);
        db.TransportOffer.Add(selfOffer);
        var selfTransport = new Transport
        {
            UserId = userA.Id,
            TransportNeedId = selfNeed.Id,
            TransportOfferId = selfOffer.Id
        };
        selfTransport.Accept(utcNow.AddDays(-6));
        selfTransport.Complete();
        db.Transports.Add(selfTransport);

        // 2. Past Accepted ride where userA is Passenger (Need owner) and userB is Driver (Offer owner).
        //    userB submitted offer-for-need, userA accepted 12 min after creation -> decider is Need owner (userA).
        var needA = CreateNeed(userA.Id, startLoc.Id, destLoc.Id, utcNow.AddHours(-2), isAd: true);
        var offerB = CreateOffer(userB.Id, startLoc.Id, destLoc.Id, vehicleB.Id, utcNow.AddDays(5), isAd: false);
        db.TransportNeed.Add(needA);
        db.TransportOffer.Add(offerB);
        var offerForNeedTransport = new Transport
        {
            UserId = userB.Id,
            TransportNeedId = needA.Id,
            TransportOfferId = offerB.Id
        };
        offerForNeedTransport.Accept(utcNow);
        db.Transports.Add(offerForNeedTransport);

        // 3. Undisputed NoShow against userA (passenger), reported by userB -> counts in completion rate denominator.
        var noShowNeed = CreateNeed(userA.Id, startLoc.Id, destLoc.Id, utcNow.AddDays(-3), isAd: false);
        var noShowOffer = CreateOffer(userB.Id, startLoc.Id, destLoc.Id, vehicleB.Id, utcNow.AddDays(-3), isAd: true);
        db.TransportNeed.Add(noShowNeed);
        db.TransportOffer.Add(noShowOffer);
        var undisputedNoShow = new Transport
        {
            UserId = userA.Id,
            TransportNeedId = noShowNeed.Id,
            TransportOfferId = noShowOffer.Id
        };
        undisputedNoShow.Accept(utcNow.AddDays(-4));
        undisputedNoShow.ReportNoShow(userB.Id, utcNow.AddDays(-3), "Passenger did not arrive");
        db.Transports.Add(undisputedNoShow);

        // 4. Disputed Open NoShow against userA (driver), reported by userB -> MUST be excluded from NoShowsAgainst.
        var disputedNeed = CreateNeed(userB.Id, startLoc.Id, destLoc.Id, utcNow.AddDays(-2), isAd: false);
        var disputedOffer = CreateOffer(userA.Id, startLoc.Id, destLoc.Id, vehicleA.Id, utcNow.AddDays(-2), isAd: true);
        db.TransportNeed.Add(disputedNeed);
        db.TransportOffer.Add(disputedOffer);
        var disputedNoShow = new Transport
        {
            UserId = userB.Id,
            TransportNeedId = disputedNeed.Id,
            TransportOfferId = disputedOffer.Id
        };
        disputedNoShow.Accept(utcNow.AddDays(-3));
        disputedNoShow.ReportNoShow(userB.Id, utcNow.AddDays(-2), "Disputed");
        db.Transports.Add(disputedNoShow);

        var disputeReport = Report.CreateForNoShow(
            userB.Id,
            disputedNoShow.Id,
            userA.Id,
            disputedOffer.Id,
            EReportTargetAdType.Offer,
            "No show");
        disputeReport.FileNoShowDispute(userA.Id, "I was at the pickup point", utcNow.AddDays(-2).AddHours(1));
        db.Reports.Add(disputeReport);

        // 5. NoShow with dismissed/resolved dispute against userB (driver) -> MUST still count against userB.
        var dismissedNeed = CreateNeed(userA.Id, startLoc.Id, destLoc.Id, utcNow.AddDays(-1), isAd: false);
        var dismissedOffer = CreateOffer(userB.Id, startLoc.Id, destLoc.Id, vehicleB.Id, utcNow.AddDays(-1), isAd: true);
        db.TransportNeed.Add(dismissedNeed);
        db.TransportOffer.Add(dismissedOffer);
        var dismissedDisputeNoShow = new Transport
        {
            UserId = userA.Id,
            TransportNeedId = dismissedNeed.Id,
            TransportOfferId = dismissedOffer.Id
        };
        dismissedDisputeNoShow.Accept(utcNow.AddDays(-2));
        dismissedDisputeNoShow.ReportNoShow(userA.Id, utcNow.AddDays(-1), "Driver no show");
        db.Transports.Add(dismissedDisputeNoShow);

        var resolvedReport = Report.CreateForNoShow(
            userA.Id,
            dismissedDisputeNoShow.Id,
            userB.Id,
            dismissedOffer.Id,
            EReportTargetAdType.Offer,
            "No show");
        resolvedReport.FileNoShowDispute(userB.Id, "Traffic", utcNow.AddDays(-1).AddMinutes(30));
        resolvedReport.Resolve(userA.Id, "Confirmed no show", utcNow.AddDays(-1).AddHours(2));
        db.Reports.Add(resolvedReport);

        await db.SaveChangesAsync();

        // Set deterministic CreatedAt / RespondedAt timestamps after SaveChanges (SaveChanges overwrites CreatedAt on Added)
        var createdBase = new DateTime(2026, 6, 1, 8, 0, 0, DateTimeKind.Utc);
        db.Entry(offerForNeedTransport).Property(t => t.CreatedAt).CurrentValue = createdBase;
        db.Entry(offerForNeedTransport).Property(t => t.RespondedAt).CurrentValue = createdBase.AddMinutes(12);
        db.Entry(undisputedNoShow).Property(t => t.CreatedAt).CurrentValue = createdBase;
        db.Entry(undisputedNoShow).Property(t => t.RespondedAt).CurrentValue = createdBase.AddMinutes(40);
        db.Entry(disputedNoShow).Property(t => t.CreatedAt).CurrentValue = createdBase;
        db.Entry(disputedNoShow).Property(t => t.RespondedAt).CurrentValue = createdBase.AddMinutes(20);
        db.Entry(dismissedDisputeNoShow).Property(t => t.CreatedAt).CurrentValue = createdBase;
        db.Entry(dismissedDisputeNoShow).Property(t => t.RespondedAt).CurrentValue = createdBase.AddMinutes(40);
        await db.SaveChangesAsync();

        var metrics = await UserReliabilityQueryHelper.GetMetricsForUsersAsync(
            db,
            [userA.Id, userB.Id, userZero.Id],
            utcNow);

        metrics.Should().ContainKeys(userA.Id, userB.Id, userZero.Id);

        // userA: 1 self-match (1 driver + 1 passenger = 1 total completed) + 1 passenger past-Accepted = 2 total completed
        //        + 1 undisputed NoShow against (disputed Open NoShow excluded) => resolved = 3 => 2/3 = 66.7%
        //        Responses where userA was decider: offerForNeedTransport (12 min, as Need owner) + disputedNoShow (20 min, as Offer owner) -> median = 16
        var mA = metrics[userA.Id];
        mA.DriverCompletedRidesCount.Should().Be(1);
        mA.PassengerCompletedRidesCount.Should().Be(2);
        mA.AcceptedCancellationCount.Should().Be(0);
        mA.LateCancellationCount.Should().Be(0);
        mA.ReliableCompletionRatePercent.Should().Be(66.7);
        mA.MedianResponseMinutes.Should().Be(16);

        // userB: 1 driver completed (offerForNeedTransport) + 1 undisputed/resolved NoShow against (dismissedDisputeNoShow) => resolved = 2 (< 3 => null)
        //        Responses where userB was decider: undisputedNoShow (40 min, as Offer owner)
        var mB = metrics[userB.Id];
        mB.DriverCompletedRidesCount.Should().Be(1);
        mB.PassengerCompletedRidesCount.Should().Be(0);
        mB.ReliableCompletionRatePercent.Should().BeNull();
        mB.MedianResponseMinutes.Should().Be(40);

        metrics[userZero.Id].Should().Be(UserReliabilityMetrics.Empty);
    }

    [Fact]
    public async Task GetMetricsForUsersAsync_AndBrowseEndpoint_BoundResponseLatencyRowsWithoutMaterializingFullHistory()
    {
        using var factory = _factory.WithWebHostBuilder(b =>
            b.UseSetting("test_database_name", Guid.NewGuid().ToString()));

        var (driverClient, driverUserId) = await RegisterUserAsync(factory, $"bounded-drv-{Guid.NewGuid():N}@rideshare.ee", "Mati", "Maasikas");
        using var _driverClient = driverClient;
        var (passengerClient, passengerUserId) = await RegisterUserAsync(factory, $"bounded-pas-{Guid.NewGuid():N}@rideshare.ee", "Tiina", "Tamm");
        using var _passengerClient = passengerClient;

        var sampleCap = UserReliabilityQueryHelper.MaxResponseLatencySamplesPerUser;
        var totalSeededRides = sampleCap + 110; // e.g. 210 rides (> 2 * sampleCap so unbounded vs bounded median diverges)

        Guid activeOfferId;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var startLoc = CreateTestLocation(driverUserId, "Tallinn");
            var destLoc = CreateTestLocation(driverUserId, "Tartu");
            var vehicle = CreateTestVehicle(driverUserId);
            db.Location.AddRange(startLoc, destLoc);
            db.Vehicle.Add(vehicle);

            var offer = CreateOffer(driverUserId, startLoc.Id, destLoc.Id, vehicle.Id, DateTime.UtcNow.AddDays(-1), isAd: true);
            db.TransportOffer.Add(offer);

            var activeOffer = CreateOffer(driverUserId, startLoc.Id, destLoc.Id, vehicle.Id, DateTime.UtcNow.AddDays(5), isAd: true);
            db.TransportOffer.Add(activeOffer);
            activeOfferId = activeOffer.Id;

            var transports = new List<Transport>(totalSeededRides);
            for (var i = 0; i < totalSeededRides; i++)
            {
                var need = CreateNeed(passengerUserId, startLoc.Id, destLoc.Id, DateTime.UtcNow.AddDays(-1), isAd: false);
                db.TransportNeed.Add(need);

                var transport = new Transport
                {
                    UserId = passengerUserId,
                    TransportNeedId = need.Id,
                    TransportOfferId = offer.Id
                };
                var respondedAt = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddHours(i);
                transport.Accept(respondedAt);
                transport.Complete();
                db.Transports.Add(transport);
                transports.Add(transport);
            }

            await db.SaveChangesAsync();

            // Oldest 110 rides have 500-minute latency; newest 100 (= sampleCap) rides have 10-minute latency.
            // Unbounded median across all 210 would be 500; bounded recent window median is 10.
            for (var i = 0; i < totalSeededRides; i++)
            {
                var latencyMinutes = i < (totalSeededRides - sampleCap) ? 500 : 10;
                var respondedAt = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddHours(i);
                db.Entry(transports[i]).Property(t => t.CreatedAt).CurrentValue = respondedAt.AddMinutes(-latencyMinutes);
                db.Entry(transports[i]).Property(t => t.RespondedAt).CurrentValue = respondedAt;
            }

            await db.SaveChangesAsync();
        }

        // Verify query-level bounding directly against DB (both single-user and multi-user queries)
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var utcNow = DateTime.UtcNow;

            var singleUserSamples = await UserReliabilityQueryHelper
                .BuildOfferOwnerResponseLatenciesForSingleUserQuery(db, driverUserId)
                .ToListAsync();
            singleUserSamples.Should().HaveCount(sampleCap);

            var batchSamples = await UserReliabilityQueryHelper
                .BuildOfferOwnerResponseLatenciesQuery(db, [driverUserId, passengerUserId])
                .ToListAsync();
            batchSamples.SelectMany(x => x).Should().HaveCount(sampleCap);

            var driverCounts = await UserReliabilityQueryHelper
                .BuildDriverCompletedCountsQuery(db, [driverUserId, passengerUserId], utcNow)
                .ToListAsync();
            driverCounts.Should().ContainSingle(r => r.UserId == driverUserId && r.Count == totalSeededRides);

            var singleMetrics = await UserReliabilityQueryHelper.GetMetricsForUsersAsync(db, [driverUserId], utcNow);
            singleMetrics[driverUserId].DriverCompletedRidesCount.Should().Be(totalSeededRides);
            singleMetrics[driverUserId].MedianResponseMinutes.Should().Be(10);

            var batchMetrics = await UserReliabilityQueryHelper.GetMetricsForUsersAsync(db, [driverUserId, passengerUserId], utcNow);
            batchMetrics[driverUserId].DriverCompletedRidesCount.Should().Be(totalSeededRides);
            batchMetrics[driverUserId].MedianResponseMinutes.Should().Be(10);
            batchMetrics[passengerUserId].PassengerCompletedRidesCount.Should().Be(totalSeededRides);
            batchMetrics[passengerUserId].MedianResponseMinutes.Should().BeNull();
        }

        // Verify browse endpoint returns bounded reliability metrics on full HTTP path
        using var anonClient = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var offersPage = await anonClient.GetFromJsonAsync<PagedResult<TransportAdListModel>>("api/v1/TransportOffers?pageSize=20");
        offersPage.Should().NotBeNull();
        var item = offersPage!.Items.Single(x => x.Id == activeOfferId);
        item.DriverCompletedRidesCount.Should().Be(totalSeededRides);
        item.MedianResponseMinutes.Should().Be(10);
        item.ReliableCompletionRatePercent.Should().Be(100.0);

        // When running against PostgreSQL, assert the executed SQL statements never materialize all 210 Transport rows
        using var verifyScope = factory.Services.CreateScope();
        var scopedDb = verifyScope.ServiceProvider.GetRequiredService<AppDbContext>();
        if (scopedDb.Database.IsRelational())
        {
            var connString = scopedDb.Database.GetConnectionString()!;

            var singleUserRowCounter = new TransportQueryRowLimitInterceptor();
            var singleUserOptions = new DbContextOptionsBuilder<AppDbContext>()
                .UseNpgsql(connString)
                .AddInterceptors(singleUserRowCounter)
                .Options;
            await using (var interceptedDb = new AppDbContext(singleUserOptions))
            {
                var metrics = await UserReliabilityQueryHelper.GetMetricsForUsersAsync(
                    interceptedDb,
                    [driverUserId],
                    DateTime.UtcNow);
                metrics[driverUserId].DriverCompletedRidesCount.Should().Be(totalSeededRides);
            }
            singleUserRowCounter.MaxRowsReturnedInSingleQuery.Should().BeLessOrEqualTo(sampleCap);
            singleUserRowCounter.TotalRowsReturnedAcrossAllQueries.Should().BeLessOrEqualTo(sampleCap + 5);

            var batchRowCounter = new TransportQueryRowLimitInterceptor();
            var batchOptions = new DbContextOptionsBuilder<AppDbContext>()
                .UseNpgsql(connString)
                .AddInterceptors(batchRowCounter)
                .Options;
            await using (var interceptedDb = new AppDbContext(batchOptions))
            {
                var metrics = await UserReliabilityQueryHelper.GetMetricsForUsersAsync(
                    interceptedDb,
                    [driverUserId, passengerUserId],
                    DateTime.UtcNow);
                metrics[driverUserId].DriverCompletedRidesCount.Should().Be(totalSeededRides);
            }
            batchRowCounter.MaxRowsReturnedInSingleQuery.Should().BeLessOrEqualTo(sampleCap + 1);
            batchRowCounter.TotalRowsReturnedAcrossAllQueries.Should().BeLessOrEqualTo(sampleCap + 10);
        }
    }

    private sealed class TransportQueryRowLimitInterceptor : DbCommandInterceptor
    {
        private int _currentQueryRows;
        public int MaxRowsReturnedInSingleQuery { get; private set; }
        public int TotalRowsReturnedAcrossAllQueries { get; private set; }

        public override InterceptionResult<DbDataReader> ReaderExecuting(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result)
        {
            _currentQueryRows = 0;
            return base.ReaderExecuting(command, eventData, result);
        }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            _currentQueryRows = 0;
            return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
        }

        public override DbDataReader ReaderExecuted(
            DbCommand command,
            CommandExecutedEventData eventData,
            DbDataReader result)
        {
            return new CountingDataReader(base.ReaderExecuted(command, eventData, result), this);
        }

        public override ValueTask<DbDataReader> ReaderExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            DbDataReader result,
            CancellationToken cancellationToken = default)
        {
            return ValueTask.FromResult<DbDataReader>(
                new CountingDataReader(base.ReaderExecuted(command, eventData, result), this));
        }

        private void RecordRow()
        {
            _currentQueryRows++;
            TotalRowsReturnedAcrossAllQueries++;
            if (_currentQueryRows > MaxRowsReturnedInSingleQuery)
            {
                MaxRowsReturnedInSingleQuery = _currentQueryRows;
            }
        }

        private sealed class CountingDataReader(DbDataReader inner, TransportQueryRowLimitInterceptor owner) : DbDataReader
        {
            public override bool Read()
            {
                var hasRow = inner.Read();
                if (hasRow)
                {
                    owner.RecordRow();
                }
                return hasRow;
            }

            public override async Task<bool> ReadAsync(CancellationToken cancellationToken)
            {
                var hasRow = await inner.ReadAsync(cancellationToken);
                if (hasRow)
                {
                    owner.RecordRow();
                }
                return hasRow;
            }

            public override bool NextResult() => inner.NextResult();
            public override Task<bool> NextResultAsync(CancellationToken cancellationToken) => inner.NextResultAsync(cancellationToken);
            public override int FieldCount => inner.FieldCount;
            public override int RecordsAffected => inner.RecordsAffected;
            public override bool HasRows => inner.HasRows;
            public override bool IsClosed => inner.IsClosed;
            public override int Depth => inner.Depth;
            public override object this[int ordinal] => inner[ordinal];
            public override object this[string name] => inner[name];
            public override bool GetBoolean(int ordinal) => inner.GetBoolean(ordinal);
            public override byte GetByte(int ordinal) => inner.GetByte(ordinal);
            public override long GetBytes(int ordinal, long dataOffset, byte[]? buffer, int bufferOffset, int length) => inner.GetBytes(ordinal, dataOffset, buffer, bufferOffset, length);
            public override char GetChar(int ordinal) => inner.GetChar(ordinal);
            public override long GetChars(int ordinal, long dataOffset, char[]? buffer, int bufferOffset, int length) => inner.GetChars(ordinal, dataOffset, buffer, bufferOffset, length);
            public override string GetDataTypeName(int ordinal) => inner.GetDataTypeName(ordinal);
            public override DateTime GetDateTime(int ordinal) => inner.GetDateTime(ordinal);
            public override decimal GetDecimal(int ordinal) => inner.GetDecimal(ordinal);
            public override double GetDouble(int ordinal) => inner.GetDouble(ordinal);
            public override Type GetFieldType(int ordinal) => inner.GetFieldType(ordinal);
            public override float GetFloat(int ordinal) => inner.GetFloat(ordinal);
            public override Guid GetGuid(int ordinal) => inner.GetGuid(ordinal);
            public override short GetInt16(int ordinal) => inner.GetInt16(ordinal);
            public override int GetInt32(int ordinal) => inner.GetInt32(ordinal);
            public override long GetInt64(int ordinal) => inner.GetInt64(ordinal);
            public override string GetName(int ordinal) => inner.GetName(ordinal);
            public override int GetOrdinal(string name) => inner.GetOrdinal(name);
            public override string GetString(int ordinal) => inner.GetString(ordinal);
            public override object GetValue(int ordinal) => inner.GetValue(ordinal);
            public override int GetValues(object[] values) => inner.GetValues(values);
            public override bool IsDBNull(int ordinal) => inner.IsDBNull(ordinal);
            public override System.Collections.IEnumerator GetEnumerator() => inner.GetEnumerator();
            protected override void Dispose(bool disposing)
            {
                if (disposing)
                {
                    inner.Dispose();
                }
                base.Dispose(disposing);
            }
            public override async ValueTask DisposeAsync()
            {
                await inner.DisposeAsync();
                await base.DisposeAsync();
            }
        }
    }

    private static User CreateTestUser(string prefix) => new()
    {
        Id = Guid.NewGuid(),
        UserName = $"{prefix}-{Guid.NewGuid():N}@rideshare.ee",
        NormalizedUserName = $"{prefix}-{Guid.NewGuid():N}@RIDESHARE.EE",
        Email = $"{prefix}-{Guid.NewGuid():N}@rideshare.ee",
        NormalizedEmail = $"{prefix}-{Guid.NewGuid():N}@RIDESHARE.EE",
        FirstName = "Test",
        LastName = "User",
        EmailConfirmed = true,
        SecurityStamp = Guid.NewGuid().ToString("N")
    };

    private static Location CreateTestLocation(Guid userId, string city) => new()
    {
        Id = Guid.NewGuid(),
        UserId = userId,
        Country = "Estonia",
        City = city,
        Address = "Test 1"
    };

    private static Vehicle CreateTestVehicle(Guid userId) => new()
    {
        Id = Guid.NewGuid(),
        UserId = userId,
        Make = "Toyota",
        Model = "Corolla",
        Number = "123ABC"
    };

    private static TransportNeed CreateNeed(Guid userId, Guid startLocId, Guid destLocId, DateTime startAt, bool isAd) => new()
    {
        Id = Guid.NewGuid(),
        UserId = userId,
        StartLocationId = startLocId,
        DestinationLocationId = destLocId,
        PersonCount = 1,
        Price = 10m,
        IsAd = isAd,
        StartAt = startAt
    };

    private static TransportOffer CreateOffer(Guid userId, Guid startLocId, Guid destLocId, Guid vehicleId, DateTime startAt, bool isAd) => new()
    {
        Id = Guid.NewGuid(),
        UserId = userId,
        StartLocationId = startLocId,
        DestinationLocationId = destLocId,
        VehicleId = vehicleId,
        AvailableSeatCount = 3,
        Price = 10m,
        IsAd = isAd,
        StartAt = startAt
    };

    private static async Task<(HttpClient Client, Guid UserId)> RegisterUserAsync(
        WebApplicationFactory<Program> factory,
        string email,
        string firstName,
        string lastName)
    {
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var resp = await client.PostAsJsonAsync("api/v1/Account/Register", new Register
        {
            Email = email,
            Password = "Password1!",
            PasswordConfirmation = "Password1!",
            FirstName = firstName,
            LastName = lastName
        });
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        var jwt = await resp.Content.ReadFromJsonAsync<JwtResponse>();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", jwt!.Token);

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var user = await db.Users.SingleAsync(u => u.Email == email);
        user.EmailConfirmed = true;
        await db.SaveChangesAsync();

        return (client, user.Id);
    }
}
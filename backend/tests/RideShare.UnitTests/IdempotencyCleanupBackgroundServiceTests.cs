using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using RideShare.Application.Interfaces;
using RideShare.Infrastructure.Services;
using Xunit;

namespace RideShare.UnitTests;

public class IdempotencyCleanupBackgroundServiceTests
{
    [Fact]
    public async Task RunSweepOnceAsync_DrainsMultipleBatches_WhenExpiredRecordsExceedBatchSize()
    {
        var store = new StubIdempotencyStore(3, 3, 2);
        var service = CreateService(store, batchSize: 3);

        var deleted = await service.RunSweepOnceAsync();

        deleted.Should().Be(8);
        store.RequestedBatchSizes.Should().Equal(3, 3, 3);
    }

    [Fact]
    public async Task RunSweepOnceAsync_StopsOnEmptyBatch_WhenExpiredCountIsExactMultipleOfBatchSize()
    {
        var store = new StubIdempotencyStore(2, 2, 0);
        var service = CreateService(store, batchSize: 2);

        var deleted = await service.RunSweepOnceAsync();

        deleted.Should().Be(4);
        store.RequestedBatchSizes.Should().Equal(2, 2, 2);
    }

    [Fact]
    public async Task RunSweepOnceAsync_StopsAtMaxBatchesPerSweepCap_WhenBacklogExceedsCap()
    {
        const int batchSize = 5;
        var store = new StubIdempotencyStore((_, _) => Task.FromResult(batchSize));
        var service = CreateService(store, batchSize: batchSize);

        var deleted = await service.RunSweepOnceAsync();

        deleted.Should().Be(batchSize * IdempotencyCleanupBackgroundService.MaxBatchesPerSweep);
        store.RequestedBatchSizes.Should().HaveCount(IdempotencyCleanupBackgroundService.MaxBatchesPerSweep);
        store.RequestedBatchSizes.Should().OnlyContain(size => size == batchSize);
    }

    [Fact]
    public async Task RunSweepOnceAsync_PropagatesCancellation_WhenCancellationRequestedBetweenBatches()
    {
        using var cts = new CancellationTokenSource();
        var calls = 0;
        var store = new StubIdempotencyStore((batchSize, _) =>
        {
            calls++;
            cts.Cancel();
            return Task.FromResult(batchSize);
        });
        var service = CreateService(store, batchSize: 2);

        var act = async () => await service.RunSweepOnceAsync(cts.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
        calls.Should().Be(1);
    }

    [Fact]
    public async Task RunSweepOnceAsync_ReturnsPurgedCountSoFar_WhenNonCancellationExceptionOccurs()
    {
        var calls = 0;
        var store = new StubIdempotencyStore((batchSize, _) =>
        {
            calls++;
            if (calls == 1)
            {
                return Task.FromResult(batchSize);
            }

            throw new InvalidOperationException("Transient database error");
        });
        var service = CreateService(store, batchSize: 2);

        var deleted = await service.RunSweepOnceAsync();

        deleted.Should().Be(2);
        calls.Should().Be(2);
    }

    [Theory]
    [InlineData(0, 500)]
    [InlineData(-10, 500)]
    [InlineData(10_000, 5000)]
    public async Task RunSweepOnceAsync_NormalizesConfiguredBatchSize_BeforePurging(
        int configuredBatchSize,
        int expectedBatchSize)
    {
        var store = new StubIdempotencyStore(0);
        var service = CreateService(store, batchSize: configuredBatchSize);

        var deleted = await service.RunSweepOnceAsync();

        deleted.Should().Be(0);
        store.RequestedBatchSizes.Should().Equal(expectedBatchSize);
    }

    private static IdempotencyCleanupBackgroundService CreateService(
        IIdempotencyStore store,
        int batchSize) =>
        new(
            store,
            Options.Create(new IdempotencyCleanupOptions
            {
                BatchSize = batchSize,
                PollingInterval = TimeSpan.FromHours(1)
            }),
            NullLogger<IdempotencyCleanupBackgroundService>.Instance);

    private sealed class StubIdempotencyStore : IIdempotencyStore
    {
        private readonly Func<int, CancellationToken, Task<int>> _purgeHandler;

        public List<int> RequestedBatchSizes { get; } = [];

        public StubIdempotencyStore(params int[] batchResults)
        {
            var queue = new Queue<int>(batchResults);
            _purgeHandler = (_, _) => Task.FromResult(queue.Count > 0 ? queue.Dequeue() : 0);
        }

        public StubIdempotencyStore(Func<int, CancellationToken, Task<int>> purgeHandler)
        {
            _purgeHandler = purgeHandler;
        }

        public Task<IdempotencyAcquireResult> TryAcquireAsync(
            Guid userId,
            string requestMethod,
            string requestPath,
            string idempotencyKey,
            string requestHash,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task CompleteAsync(
            Guid recordId,
            int statusCode,
            string contentType,
            string? responseBody,
            string? locationHeader,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task ReleaseAsync(Guid recordId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<int> PurgeExpiredAsync(int batchSize = 500, CancellationToken cancellationToken = default)
        {
            RequestedBatchSizes.Add(batchSize);
            return _purgeHandler(batchSize, cancellationToken);
        }
    }
}
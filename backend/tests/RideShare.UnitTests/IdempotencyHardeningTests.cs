using System.Security.Claims;
using System.Text;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Routing;
using RideShare.API.Configuration;
using RideShare.Application.Interfaces;
using RideShare.Infrastructure.Repositories;
using Xunit;

namespace RideShare.UnitTests;

public class IdempotencyHardeningTests
{
    [Fact]
    public void IdempotencyMutationState_TracksCommittedWritesAndIgnoresEmptyOrAbortedTransactions()
    {
        var state = new IdempotencyMutationState();
        state.HasCommitted.Should().BeFalse();

        // Empty read-only transaction commit must NOT mark HasCommitted
        state.BeginTransaction();
        state.CommitTransaction();
        state.EndTransaction();
        state.HasCommitted.Should().BeFalse();

        // Write inside aborted transaction must NOT mark HasCommitted
        state.BeginTransaction();
        state.RecordWrite();
        state.EndTransaction();
        state.HasCommitted.Should().BeFalse();

        // Write inside committed transaction marks HasCommitted
        state.BeginTransaction();
        state.RecordWrite();
        state.CommitTransaction();
        state.EndTransaction();
        state.HasCommitted.Should().BeTrue();

        // Non-transaction write marks HasCommitted
        var directState = new IdempotencyMutationState();
        directState.RecordWrite();
        directState.HasCommitted.Should().BeTrue();
    }

    [Fact]
    public async Task IdempotencyFilter_DoesNotReleaseRecord_WhenNextThrowsAfterCommit()
    {
        var store = new RecordingIdempotencyStore();
        var mutationState = new IdempotencyMutationState();
        var filter = new IdempotencyFilter(store, mutationState);
        var context = CreateResourceExecutingContext("key-after-commit");

        var act = async () => await filter.OnResourceExecutionAsync(
            context,
            () =>
            {
                mutationState.RecordWrite();
                throw new InvalidOperationException("Post-commit failure");
            });

        await act.Should().ThrowAsync<InvalidOperationException>();
        store.ReleasedRecordIds.Should().BeEmpty();
        store.CompletedCalls.Should().BeEmpty();
    }

    [Fact]
    public async Task IdempotencyFilter_DoesNotReleaseRecord_WhenExecutedExceptionIsUnhandledAfterCommit()
    {
        var store = new RecordingIdempotencyStore();
        var mutationState = new IdempotencyMutationState();
        var filter = new IdempotencyFilter(store, mutationState);
        var context = CreateResourceExecutingContext("key-unhandled-after-commit");

        await filter.OnResourceExecutionAsync(
            context,
            () =>
            {
                mutationState.RecordWrite();
                var executed = CreateResourceExecutedContext(context);
                executed.Exception = new InvalidOperationException("Unhandled post-commit exception");
                return Task.FromResult(executed);
            });

        store.ReleasedRecordIds.Should().BeEmpty();
        store.CompletedCalls.Should().BeEmpty();
    }

    [Fact]
    public async Task IdempotencyFilter_ReleasesRecord_WhenNextThrowsBeforeCommit()
    {
        var store = new RecordingIdempotencyStore();
        var mutationState = new IdempotencyMutationState();
        var filter = new IdempotencyFilter(store, mutationState);
        var context = CreateResourceExecutingContext("key-before-commit");

        var act = async () => await filter.OnResourceExecutionAsync(
            context,
            () => throw new InvalidOperationException("Pre-commit failure"));

        await act.Should().ThrowAsync<InvalidOperationException>();
        store.ReleasedRecordIds.Should().ContainSingle().Which.Should().Be(store.AcquiredRecordId);
        store.CompletedCalls.Should().BeEmpty();
    }

    [Fact]
    public async Task IdempotencyFilter_CompletesIdempotencyIndependentlyOfRequestAborted_WhenClientDisconnectsAfterCommit()
    {
        var store = new RecordingIdempotencyStore();
        var mutationState = new IdempotencyMutationState();
        var filter = new IdempotencyFilter(store, mutationState);

        using var abortedCts = new CancellationTokenSource();
        var context = CreateResourceExecutingContext("key-client-abort", abortedCts.Token);

        await filter.OnResourceExecutionAsync(
            context,
            async () =>
            {
                mutationState.RecordWrite();
                abortedCts.Cancel();

                var resultExecuting = CreateResultExecutingContext(context);
                await filter.OnResultExecutionAsync(
                    resultExecuting,
                    async () =>
                    {
                        context.HttpContext.RequestAborted.IsCancellationRequested.Should().BeFalse();
                        context.HttpContext.Response.StatusCode = StatusCodes.Status201Created;
                        context.HttpContext.Response.ContentType = "application/json; charset=utf-8";
                        context.HttpContext.Response.Headers.Location = "/api/v1/Vehicles/123";
                        var bytes = Encoding.UTF8.GetBytes("{\"id\":\"123\"}");
                        await context.HttpContext.Response.Body.WriteAsync(bytes, context.HttpContext.RequestAborted);
                        return new ResultExecutedContext(
                            resultExecuting,
                            resultExecuting.Filters,
                            resultExecuting.Result,
                            resultExecuting.Controller);
                    });

                context.HttpContext.RequestAborted.IsCancellationRequested.Should().BeTrue();
                return CreateResourceExecutedContext(context);
            });

        store.ReleasedRecordIds.Should().BeEmpty();
        var completed = store.CompletedCalls.Should().ContainSingle().Subject;
        completed.RecordId.Should().Be(store.AcquiredRecordId);
        completed.StatusCode.Should().Be(StatusCodes.Status201Created);
        completed.ResponseBody.Should().Be("{\"id\":\"123\"}");
        completed.LocationHeader.Should().Be("/api/v1/Vehicles/123");
        completed.CancellationToken.Should().Be(CancellationToken.None);
    }

    private static ResourceExecutingContext CreateResourceExecutingContext(
        string idempotencyKey,
        CancellationToken requestAborted = default)
    {
        var httpContext = new DefaultHttpContext
        {
            RequestAborted = requestAborted
        };
        httpContext.Request.Method = HttpMethods.Post;
        httpContext.Request.Path = "/api/v1/Vehicles";
        httpContext.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes("{\"number\":\"123\"}"));
        httpContext.Request.Headers[IdempotencyHeaders.Key] = idempotencyKey;
        httpContext.Response.Body = new MemoryStream();
        httpContext.User = new ClaimsPrincipal(new ClaimsIdentity(
        [
            new Claim(ClaimTypes.NameIdentifier, Guid.NewGuid().ToString())
        ], "Test"));

        var actionContext = new ActionContext(httpContext, new RouteData(), new ActionDescriptor());
        return new ResourceExecutingContext(actionContext, new List<IFilterMetadata>(), new List<IValueProviderFactory>());
    }

    private static ResourceExecutedContext CreateResourceExecutedContext(ResourceExecutingContext context) =>
        new(context, context.Filters);

    private static ResultExecutingContext CreateResultExecutingContext(ResourceExecutingContext context) =>
        new(context, context.Filters, new OkResult(), controller: new object());

    private sealed class RecordingIdempotencyStore : IIdempotencyStore
    {
        public Guid AcquiredRecordId { get; } = Guid.NewGuid();
        public List<Guid> ReleasedRecordIds { get; } = [];
        public List<(Guid RecordId, int StatusCode, string? ResponseBody, string? LocationHeader, CancellationToken CancellationToken)> CompletedCalls { get; } = [];

        public Task<IdempotencyAcquireResult> TryAcquireAsync(
            Guid userId,
            string requestMethod,
            string requestPath,
            string idempotencyKey,
            string requestHash,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new IdempotencyAcquireResult(IdempotencyAcquireStatus.Acquired, AcquiredRecordId));

        public Task CompleteAsync(
            Guid recordId,
            int statusCode,
            string contentType,
            string? responseBody,
            string? locationHeader,
            CancellationToken cancellationToken = default)
        {
            CompletedCalls.Add((recordId, statusCode, responseBody, locationHeader, cancellationToken));
            return Task.CompletedTask;
        }

        public Task ReleaseAsync(Guid recordId, CancellationToken cancellationToken = default)
        {
            ReleasedRecordIds.Add(recordId);
            return Task.CompletedTask;
        }

        public Task<int> PurgeExpiredAsync(int batchSize = 500, CancellationToken cancellationToken = default) =>
            Task.FromResult(0);
    }
}
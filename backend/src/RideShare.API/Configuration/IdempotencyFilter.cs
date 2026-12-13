using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using RideShare.Application.DTOs.Common;
using RideShare.Application.Interfaces;

namespace RideShare.API.Configuration;

/// <summary>
/// HTTP header constants for idempotent requests.
/// </summary>
public static class IdempotencyHeaders
{
    /// <summary>
    /// Request header name carrying the client-generated idempotency key.
    /// </summary>
    public const string Key = "Idempotency-Key";

    /// <summary>
    /// Response header emitted when a stored idempotent response is replayed.
    /// </summary>
    public const string Replayed = "Idempotency-Replayed";

    /// <summary>
    /// Maximum allowed length for <see cref="Key"/>.
    /// </summary>
    public const int MaxKeyLength = 128;

    private const string ValidatedKeyItemKey = "__ValidatedIdempotencyKey";

    /// <summary>
    /// Extracts and validates an optional <c>Idempotency-Key</c> header from <paramref name="headers"/>.
    /// </summary>
    public static bool TryExtractKey(IHeaderDictionary headers, out string? key, out string? errorTitle)
    {
        key = null;
        errorTitle = null;

        if (!headers.TryGetValue(Key, out var rawHeaderValues))
        {
            return true;
        }

        if (rawHeaderValues.Count > 1)
        {
            errorTitle = "Multiple Idempotency-Key headers are not supported.";
            return false;
        }

        var trimmed = rawHeaderValues[0]?.Trim() ?? string.Empty;
        if (trimmed.Length == 0)
        {
            errorTitle = "Idempotency-Key header cannot be empty.";
            return false;
        }

        if (trimmed.Length > MaxKeyLength)
        {
            errorTitle = $"Idempotency-Key header cannot exceed {MaxKeyLength} characters.";
            return false;
        }

        key = trimmed;
        return true;
    }

    /// <summary>
    /// Writes a standardized RFC 7807 HTTP 400 validation problem for an invalid <c>Idempotency-Key</c> header.
    /// </summary>
    public static Task WriteValidationProblemAsync(HttpContext httpContext, string title)
    {
        var errors = new Dictionary<string, string[]>
        {
            [Key] = [title]
        };
        var problem = ApiProblemDetails.CreateValidation(
            httpContext,
            errors,
            title: title,
            errorCode: ApiErrorCodes.InvalidIdempotencyKey);

        return ApiProblemDetails.WriteProblemAsync(
            httpContext,
            problem,
            httpContext.RequestAborted);
    }

    /// <summary>
    /// Stores the validated <c>Idempotency-Key</c> on <see cref="HttpContext.Items"/> for the current request.
    /// </summary>
    public static void SetValidatedKey(HttpContext httpContext, string? key)
    {
        if (key != null)
        {
            httpContext.Items[ValidatedKeyItemKey] = key;
        }
    }

    /// <summary>
    /// Returns the validated <c>Idempotency-Key</c> previously stored by <see cref="ValidateIdempotencyKeyAttribute"/>.
    /// </summary>
    public static string? GetValidatedKey(HttpContext httpContext) =>
        httpContext.Items.TryGetValue(ValidatedKeyItemKey, out var value) ? value as string : null;
}

/// <summary>
/// Validates the optional <c>Idempotency-Key</c> header on endpoints that handle idempotency keys directly.
/// </summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
public sealed class ValidateIdempotencyKeyAttribute : Attribute, IAsyncActionFilter
{
    /// <inheritdoc />
    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        if (!IdempotencyHeaders.TryExtractKey(context.HttpContext.Request.Headers, out var key, out var errorTitle))
        {
            await IdempotencyHeaders.WriteValidationProblemAsync(context.HttpContext, errorTitle!);
            context.Result = new EmptyResult();
            return;
        }

        IdempotencyHeaders.SetValidatedKey(context.HttpContext, key);
        await next();
    }
}

/// <summary>
/// Enables optional <c>Idempotency-Key</c> deduplication and response replay on a controller action.
/// </summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
public sealed class IdempotentAttribute : Attribute, IFilterFactory
{
    /// <inheritdoc />
    public bool IsReusable => false;

    /// <inheritdoc />
    public IFilterMetadata CreateInstance(IServiceProvider serviceProvider) =>
        serviceProvider.GetRequiredService<IdempotencyFilter>();
}

/// <summary>
/// ASP.NET Core resource filter implementing <c>Idempotency-Key</c> deduplication and response replay.
/// </summary>
public sealed class IdempotencyFilter : IAsyncResourceFilter, IAsyncResultFilter
{
    private const string ActiveBufferItemKey = "__IdempotencyResponseBuffered";
    private readonly IIdempotencyStore _store;
    private readonly IIdempotencyMutationState _mutationState;

    /// <summary>
    /// Initializes a new instance of <see cref="IdempotencyFilter"/>.
    /// </summary>
    public IdempotencyFilter(
        IIdempotencyStore store,
        IIdempotencyMutationState mutationState)
    {
        _store = store;
        _mutationState = mutationState;
    }

    /// <inheritdoc />
    public async Task OnResourceExecutionAsync(ResourceExecutingContext context, ResourceExecutionDelegate next)
    {
        var httpContext = context.HttpContext;
        if (!IdempotencyHeaders.TryExtractKey(httpContext.Request.Headers, out var key, out var errorTitle))
        {
            await IdempotencyHeaders.WriteValidationProblemAsync(httpContext, errorTitle!);
            return;
        }

        if (key is null)
        {
            await next();
            return;
        }

        var userId = httpContext.User.GetUserId();
        if (!userId.HasValue)
        {
            await next();
            return;
        }

        var requestHash = await ComputeRequestBodyHashAsync(httpContext.Request, httpContext.RequestAborted);
        var path = httpContext.Request.Path.Value ?? string.Empty;

        var acquireResult = await _store.TryAcquireAsync(
            userId.Value,
            httpContext.Request.Method,
            path,
            key,
            requestHash,
            httpContext.RequestAborted);

        switch (acquireResult.Status)
        {
            case IdempotencyAcquireStatus.PayloadMismatch:
                await WriteProblemAsync(
                    httpContext,
                    StatusCodes.Status409Conflict,
                    "Idempotency-Key was already used with a different request payload.",
                    errorCode: ApiErrorCodes.IdempotencyKeyPayloadMismatch);
                return;

            case IdempotencyAcquireStatus.InProgress:
                await WriteProblemAsync(
                    httpContext,
                    StatusCodes.Status409Conflict,
                    "A request with this Idempotency-Key is currently in progress. Please retry shortly.",
                    errorCode: ApiErrorCodes.IdempotencyKeyInProgress);
                return;

            case IdempotencyAcquireStatus.Replay when acquireResult.Replay != null:
                await WriteReplayAsync(httpContext, acquireResult.Replay);
                return;
        }

        var recordId = acquireResult.RecordId!.Value;
        var originalBody = httpContext.Response.Body;
        await using var responseBuffer = new MemoryStream();
        httpContext.Response.Body = responseBuffer;
        httpContext.Items[ActiveBufferItemKey] = true;

        ResourceExecutedContext executed;
        try
        {
            executed = await next();
        }
        catch
        {
            httpContext.Response.Body = originalBody;
            httpContext.Items.Remove(ActiveBufferItemKey);
            if (!_mutationState.HasCommitted)
            {
                await _store.ReleaseAsync(recordId, CancellationToken.None);
            }

            throw;
        }
        finally
        {
            httpContext.Response.Body = originalBody;
            httpContext.Items.Remove(ActiveBufferItemKey);
        }

        if (executed.Exception != null && !executed.ExceptionHandled)
        {
            if (!_mutationState.HasCommitted)
            {
                await _store.ReleaseAsync(recordId, CancellationToken.None);
            }

            return;
        }

        var statusCode = httpContext.Response.StatusCode;
        if (statusCode is >= 200 and < 300)
        {
            var responseBytes = responseBuffer.ToArray();
            var responseBody = responseBytes.Length > 0
                ? Encoding.UTF8.GetString(responseBytes)
                : null;
            var contentType = httpContext.Response.ContentType ?? "application/json; charset=utf-8";
            var locationHeader = httpContext.Response.Headers.Location.ToString();

            await _store.CompleteAsync(
                recordId,
                statusCode,
                contentType,
                responseBody,
                locationHeader,
                CancellationToken.None);
        }
        else if (!_mutationState.HasCommitted)
        {
            await _store.ReleaseAsync(recordId, CancellationToken.None);
        }

        responseBuffer.Position = 0;
        try
        {
            await responseBuffer.CopyToAsync(originalBody, httpContext.RequestAborted);
        }
        catch (OperationCanceledException) when (httpContext.RequestAborted.IsCancellationRequested)
        {
            // Client closed the socket while reading the response; idempotent state is already stored.
        }
    }

    /// <inheritdoc />
    public async Task OnResultExecutionAsync(ResultExecutingContext context, ResultExecutionDelegate next)
    {
        var httpContext = context.HttpContext;
        if (!_mutationState.HasCommitted || !httpContext.Items.ContainsKey(ActiveBufferItemKey))
        {
            await next();
            return;
        }

        // Result writes into the in-memory response buffer; isolate serialization from client disconnect
        // so the committed idempotent response is captured and persisted via CompleteAsync.
        var originalAborted = httpContext.RequestAborted;
        httpContext.RequestAborted = CancellationToken.None;
        try
        {
            await next();
        }
        finally
        {
            httpContext.RequestAborted = originalAborted;
        }
    }

    private static async Task<string> ComputeRequestBodyHashAsync(HttpRequest request, CancellationToken cancellationToken)
    {
        request.EnableBuffering();
        request.Body.Position = 0;
        try
        {
            using var buffer = new MemoryStream();
            await request.Body.CopyToAsync(buffer, cancellationToken);
            var hash = SHA256.HashData(buffer.GetBuffer().AsSpan(0, (int)buffer.Length));
            return Convert.ToHexString(hash).ToLowerInvariant();
        }
        finally
        {
            request.Body.Position = 0;
        }
    }

    private static async Task WriteReplayAsync(HttpContext httpContext, IdempotencyReplayData replay)
    {
        httpContext.Response.StatusCode = replay.StatusCode;
        httpContext.Response.ContentType = replay.ContentType;
        if (!string.IsNullOrWhiteSpace(replay.LocationHeader))
        {
            httpContext.Response.Headers.Location = replay.LocationHeader;
        }

        httpContext.Response.Headers[IdempotencyHeaders.Replayed] = "true";

        if (!string.IsNullOrEmpty(replay.ResponseBody))
        {
            var bytes = Encoding.UTF8.GetBytes(replay.ResponseBody);
            await httpContext.Response.Body.WriteAsync(bytes, httpContext.RequestAborted);
        }
    }

    private static Task WriteProblemAsync(
        HttpContext httpContext,
        int statusCode,
        string title,
        string? errorCode = null) =>
        ApiProblemDetails.WriteProblemAsync(
            httpContext,
            statusCode,
            title,
            errorCode,
            cancellationToken: httpContext.RequestAborted);
}
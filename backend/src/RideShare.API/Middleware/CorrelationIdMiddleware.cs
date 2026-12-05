using System.Diagnostics;
using Serilog.Context;

namespace RideShare.API.Middleware;

/// <summary>
/// Propagates or generates a safe request correlation ID and enriches structured logs with CorrelationId and TraceId.
/// </summary>
public class CorrelationIdMiddleware
{
    /// <summary>
    /// HTTP header name used to propagate correlation IDs across services.
    /// </summary>
    public const string HeaderName = "X-Correlation-ID";
    private const int MaxLength = 64;
    private readonly RequestDelegate _next;

    /// <summary>
    /// Initializes a new instance of <see cref="CorrelationIdMiddleware"/>.
    /// </summary>
    public CorrelationIdMiddleware(RequestDelegate next)
    {
        _next = next;
    }

    /// <summary>
    /// Assigns a safe correlation ID to the request, echoes it in response headers, and enriches Serilog LogContext.
    /// </summary>
    public async Task InvokeAsync(HttpContext context)
    {
        var correlationId = ResolveSafeCorrelationId(context.Request.Headers[HeaderName].FirstOrDefault());
        context.TraceIdentifier = correlationId;

        context.Response.OnStarting(() =>
        {
            context.Response.Headers[HeaderName] = correlationId;
            return Task.CompletedTask;
        });

        var traceId = Activity.Current?.TraceId.ToString() ?? correlationId;

        using (LogContext.PushProperty("CorrelationId", correlationId))
        using (LogContext.PushProperty("TraceId", traceId))
        {
            await _next(context);
        }
    }

    private static string ResolveSafeCorrelationId(string? incoming)
    {
        if (string.IsNullOrWhiteSpace(incoming))
        {
            return Guid.NewGuid().ToString("N");
        }

        var trimmed = incoming.Trim();
        if (trimmed.Length == 0 || trimmed.Length > MaxLength)
        {
            return Guid.NewGuid().ToString("N");
        }

        foreach (var ch in trimmed)
        {
            if (!(char.IsAsciiLetterOrDigit(ch) || ch == '-' || ch == '_' || ch == '.'))
            {
                return Guid.NewGuid().ToString("N");
            }
        }

        return trimmed;
    }
}
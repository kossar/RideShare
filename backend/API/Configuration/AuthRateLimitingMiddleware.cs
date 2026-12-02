using System.Collections.Concurrent;
using Microsoft.AspNetCore.Mvc;

namespace API.Configuration;

/// <summary>
/// Lightweight fixed-window rate limiter for authentication endpoints (Login/Register).
/// TODO(#19): Replace with built-in ASP.NET Core RateLimiting middleware after upgrading to .NET 10 LTS.
/// </summary>
public class AuthRateLimitingMiddleware
{
    private readonly RequestDelegate _next;
    private readonly bool _enabled;
    private readonly int _permitLimit;
    private readonly TimeSpan _window;
    private readonly ConcurrentDictionary<string, Counter> _counters = new();

    /// <summary>
    /// Initializes a new instance of <see cref="AuthRateLimitingMiddleware"/>.
    /// </summary>
    /// <param name="next">The next middleware in the pipeline.</param>
    /// <param name="configuration">Application configuration.</param>
    public AuthRateLimitingMiddleware(RequestDelegate next, IConfiguration configuration)
    {
        _next = next;
        _enabled = configuration.GetValue("RateLimiting:Enabled", true);
        _permitLimit = Math.Max(1, configuration.GetValue("RateLimiting:AuthPermitLimit", 10));
        _window = TimeSpan.FromSeconds(Math.Max(1, configuration.GetValue("RateLimiting:AuthWindowSeconds", 60)));
    }

    /// <summary>
    /// Enforces rate limiting on authentication endpoints before passing to the next middleware.
    /// </summary>
    /// <param name="context">Current HTTP context.</param>
    public async Task InvokeAsync(HttpContext context)
    {
        if (_enabled && IsAuthEndpoint(context.Request.Path))
        {
            var clientIp = context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
            var key = $"{clientIp}:{context.Request.Path.Value?.ToLowerInvariant()}";
            var now = DateTimeOffset.UtcNow;

            var counter = _counters.GetOrAdd(key, _ => new Counter(now + _window));
            var allowed = counter.TryAcquire(now, _permitLimit, _window, out var retryAfterSeconds);

            if (!allowed)
            {
                context.Response.StatusCode = StatusCodes.Status429TooManyRequests;
                context.Response.Headers.RetryAfter = retryAfterSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture);
                context.Response.ContentType = "application/problem+json";

                var problem = new ProblemDetails
                {
                    Status = StatusCodes.Status429TooManyRequests,
                    Title = "Too many requests. Please try again later.",
                    Instance = context.Request.Path
                };
                await context.Response.WriteAsJsonAsync(problem);
                return;
            }
        }

        await _next(context);
    }

    private static bool IsAuthEndpoint(PathString path)
    {
        var value = path.Value;
        return value != null &&
               (value.EndsWith("/account/login", StringComparison.OrdinalIgnoreCase) ||
                value.EndsWith("/account/register", StringComparison.OrdinalIgnoreCase));
    }

    private sealed class Counter
    {
        private readonly object _lock = new();
        private DateTimeOffset _windowEndsAt;
        private int _count;

        public Counter(DateTimeOffset windowEndsAt)
        {
            _windowEndsAt = windowEndsAt;
        }

        public bool TryAcquire(DateTimeOffset now, int limit, TimeSpan window, out int retryAfterSeconds)
        {
            lock (_lock)
            {
                if (now >= _windowEndsAt)
                {
                    _windowEndsAt = now + window;
                    _count = 0;
                }

                if (_count >= limit)
                {
                    retryAfterSeconds = Math.Max(1, (int)Math.Ceiling((_windowEndsAt - now).TotalSeconds));
                    return false;
                }

                _count++;
                retryAfterSeconds = 0;
                return true;
            }
        }
    }
}
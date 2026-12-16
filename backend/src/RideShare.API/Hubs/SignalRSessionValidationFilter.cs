using Microsoft.AspNetCore.SignalR;
using RideShare.API.Configuration;
using RideShare.API.Services;

namespace RideShare.API.Hubs;

/// <summary>
/// SignalR hub filter that enforces active user and session-family validation on hub connect and method invocations.
/// </summary>
public sealed class SignalRSessionValidationFilter : IHubFilter
{
    private readonly ILogger<SignalRSessionValidationFilter> _logger;

    /// <summary>
    /// Initializes a new instance of <see cref="SignalRSessionValidationFilter"/>.
    /// </summary>
    public SignalRSessionValidationFilter(ILogger<SignalRSessionValidationFilter> logger)
    {
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task OnConnectedAsync(
        HubLifetimeContext context,
        Func<HubLifetimeContext, Task> next)
    {
        var userId = context.Context.User?.GetUserId();
        var sessionId = context.Context.User?.GetSessionId();
        if (!userId.HasValue || !sessionId.HasValue)
        {
            context.Context.Abort();
            return;
        }

        var sessionValidator = context.ServiceProvider.GetRequiredService<TokenSessionValidator>();
        var validation = await sessionValidator.ValidateAsync(
            context.Context.User,
            context.Context.ConnectionAborted);
        if (!validation.IsValid)
        {
            _logger.LogWarning(
                "Aborted SignalR connection {ConnectionId} for user {UserId} during connect: {Reason}",
                context.Context.ConnectionId,
                userId.Value,
                validation.FailureReason);
            context.Context.Abort();
            return;
        }

        await next(context);
    }

    /// <inheritdoc />
    public async ValueTask<object?> InvokeMethodAsync(
        HubInvocationContext invocationContext,
        Func<HubInvocationContext, ValueTask<object?>> next)
    {
        var userId = invocationContext.Context.User?.GetUserId();
        if (!userId.HasValue)
        {
            invocationContext.Context.Abort();
            throw new HubException("Authentication required.");
        }

        var sessionValidator = invocationContext.ServiceProvider.GetRequiredService<TokenSessionValidator>();
        var validation = await sessionValidator.ValidateAsync(
            invocationContext.Context.User,
            invocationContext.Context.ConnectionAborted);
        if (!validation.IsValid)
        {
            _logger.LogWarning(
                "Rejected SignalR {HubMethod} for user {UserId}: {Reason}",
                invocationContext.HubMethodName,
                userId.Value,
                validation.FailureReason);
            await invocationContext.Hub.Groups.RemoveFromGroupAsync(
                invocationContext.Context.ConnectionId,
                RidesHub.GetUserGroupName(userId.Value));
            invocationContext.Context.Abort();
            throw new HubException(validation.FailureReason ?? "Session is no longer active.");
        }

        return await next(invocationContext);
    }
}
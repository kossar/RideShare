using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using RideShare.API.Configuration;
using RideShare.API.Services;
using RideShare.Application.Interfaces;

namespace RideShare.API.Hubs;

/// <summary>
/// Real-time SignalR hub for ride chat messages, user notifications, and match status updates.
/// </summary>
[Authorize(AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme)]
public sealed class RidesHub : Hub
{
    /// <summary>
    /// SignalR client event names emitted by <see cref="RidesHub"/>.
    /// </summary>
    public static class Events
    {
        /// <summary>
        /// Broadcast when a new chat message is sent in a ride match.
        /// </summary>
        public const string ChatMessageReceived = "ChatMessageReceived";

        /// <summary>
        /// Broadcast to a user when a new in-app notification is created.
        /// </summary>
        public const string NotificationCreated = "NotificationCreated";

        /// <summary>
        /// Broadcast to match participants when a ride match is created or changes status.
        /// </summary>
        public const string MatchStatusChanged = "MatchStatusChanged";
    }

    private readonly IUnitOfWork _unitOfWork;
    private readonly TokenSessionValidator _sessionValidator;
    private readonly SignalRConnectionRegistry _connectionRegistry;
    private readonly ILogger<RidesHub> _logger;

    /// <summary>
    /// Initializes a new instance of <see cref="RidesHub"/>.
    /// </summary>
    public RidesHub(
        IUnitOfWork unitOfWork,
        TokenSessionValidator sessionValidator,
        SignalRConnectionRegistry connectionRegistry,
        ILogger<RidesHub> logger)
    {
        _unitOfWork = unitOfWork;
        _sessionValidator = sessionValidator;
        _connectionRegistry = connectionRegistry;
        _logger = logger;
    }

    /// <summary>
    /// Returns the SignalR group name scoped to a single authenticated user.
    /// </summary>
    public static string GetUserGroupName(Guid userId) => $"user:{userId:D}";

    /// <summary>
    /// Returns the SignalR group name scoped to a single ride match.
    /// </summary>
    public static string GetRideGroupName(Guid transportId) => $"ride:{transportId:D}";

    /// <inheritdoc />
    public override async Task OnConnectedAsync()
    {
        var userId = Context.User?.GetUserId();
        var sessionId = Context.User?.GetSessionId();
        if (!userId.HasValue || !sessionId.HasValue)
        {
            Context.Abort();
            return;
        }

        _connectionRegistry.Register(Context.ConnectionId, userId.Value, sessionId.Value, Context);

        var validation = await _sessionValidator.ValidateAsync(Context.User, Context.ConnectionAborted);
        if (!validation.IsValid)
        {
            _connectionRegistry.Unregister(Context.ConnectionId);
            _logger.LogWarning(
                "Aborted SignalR connection {ConnectionId} for user {UserId} during connect: {Reason}",
                Context.ConnectionId,
                userId.Value,
                validation.FailureReason);
            Context.Abort();
            return;
        }

        await Groups.AddToGroupAsync(
            Context.ConnectionId,
            GetUserGroupName(userId.Value),
            Context.ConnectionAborted);

        await base.OnConnectedAsync();
    }

    /// <inheritdoc />
    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        _connectionRegistry.Unregister(Context.ConnectionId);
        await base.OnDisconnectedAsync(exception);
    }

    /// <summary>
    /// Subscribes the authenticated connection to real-time updates for a ride match after verifying participant authorization.
    /// </summary>
    public async Task JoinRide(Guid transportId)
    {
        var userId = Context.User?.GetUserId();
        if (!userId.HasValue)
        {
            throw new HubException("Authentication required.");
        }

        var validation = await _sessionValidator.ValidateAsync(Context.User, Context.ConnectionAborted);
        if (!validation.IsValid)
        {
            _logger.LogWarning(
                "Rejected SignalR JoinRide for user {UserId} on transport {TransportId}: {Reason}",
                userId.Value,
                transportId,
                validation.FailureReason);
            await Groups.RemoveFromGroupAsync(Context.ConnectionId, GetUserGroupName(userId.Value));
            throw new HubException(validation.FailureReason ?? "Session is no longer active.");
        }

        if (transportId == Guid.Empty)
        {
            throw new HubException("Invalid ride match identifier.");
        }

        var access = await _unitOfWork.Transports.GetChatAccessInfoAsync(transportId, Context.ConnectionAborted);
        if (access == null)
        {
            throw new HubException("Ride match not found.");
        }

        if (access.NeedUserId != userId.Value && access.OfferUserId != userId.Value)
        {
            _logger.LogWarning(
                "Rejected unauthorized SignalR JoinRide attempt by user {UserId} for transport {TransportId}.",
                userId.Value,
                transportId);
            throw new HubException("You are not authorized to join this ride.");
        }

        await Groups.AddToGroupAsync(
            Context.ConnectionId,
            GetRideGroupName(transportId),
            Context.ConnectionAborted);
    }

    /// <summary>
    /// Unsubscribes the connection from real-time updates for a ride match.
    /// </summary>
    public async Task LeaveRide(Guid transportId)
    {
        if (transportId == Guid.Empty)
        {
            return;
        }

        await Groups.RemoveFromGroupAsync(Context.ConnectionId, GetRideGroupName(transportId));
    }
}
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using RideShare.API.Configuration;
using RideShare.Application.Services;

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

        /// <summary>
        /// Broadcast to match participants when a driver or passenger updates their ride-day check-in status.
        /// </summary>
        public const string RideCheckInUpdated = "RideCheckInUpdated";

        /// <summary>
        /// Broadcast to accepted passengers when a driver updates or stops sharing live ride-day location.
        /// </summary>
        public const string RideLocationUpdated = "RideLocationUpdated";
    }

    private readonly IChatService _chatService;
    private readonly SignalRConnectionRegistry _connectionRegistry;

    /// <summary>
    /// Initializes a new instance of <see cref="RidesHub"/>.
    /// </summary>
    public RidesHub(
        IChatService chatService,
        SignalRConnectionRegistry connectionRegistry)
    {
        _chatService = chatService;
        _connectionRegistry = connectionRegistry;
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

        var accessResult = await _chatService.AuthorizeRideChannelAsync(
            transportId,
            userId.Value,
            Context.ConnectionAborted);
        if (!accessResult.IsSuccess)
        {
            throw new HubException(accessResult.ErrorMessage ?? "You are not authorized to join this ride.");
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
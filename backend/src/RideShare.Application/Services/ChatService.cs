using System.Text;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using RideShare.Application.Common;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Transport;
using RideShare.Application.Interfaces;
using RideShare.Application.Validators;
using RideShare.Domain.Entities;
using RideShare.Domain.Enums;

namespace RideShare.Application.Services;

public class ChatService : IChatService
{
    private const int DefaultLimit = 100;
    private const int MaxLimit = 100;
    private readonly IUnitOfWork _unitOfWork;
    private readonly INotificationService _notificationService;
    private readonly IRealtimeNotifier _realtimeNotifier;
    private readonly ILogger<ChatService> _logger;

    public ChatService(
        IUnitOfWork unitOfWork,
        INotificationService notificationService,
        IRealtimeNotifier? realtimeNotifier = null,
        ILogger<ChatService>? logger = null)
    {
        _unitOfWork = unitOfWork;
        _notificationService = notificationService;
        _realtimeNotifier = realtimeNotifier ?? NullRealtimeNotifier.Instance;
        _logger = logger ?? NullLogger<ChatService>.Instance;
    }

    public async Task<ServiceResult<ChatMessagesResponse>> GetMessagesAsync(
        Guid transportId,
        Guid actingUserId,
        int limit = DefaultLimit,
        Guid? before = null,
        Guid? after = null,
        CancellationToken cancellationToken = default)
    {
        var access = await _unitOfWork.Transports.GetChatAccessInfoAsync(transportId, cancellationToken);
        if (access == null)
        {
            return ServiceResult.NotFound<ChatMessagesResponse>("Transport match not found.");
        }

        if (!IsParticipant(access, actingUserId))
        {
            return ServiceResult.Forbidden<ChatMessagesResponse>("You are not a participant of this ride match.");
        }

        if (before.HasValue && after.HasValue)
        {
            return ServiceResult.BadRequest<ChatMessagesResponse>("Specify either 'before' or 'after', not both.");
        }

        if (before == Guid.Empty || after == Guid.Empty)
        {
            return ServiceResult.BadRequest<ChatMessagesResponse>("Cursor message ID must be a valid non-empty GUID.");
        }

        var clampedLimit = limit <= 0 ? DefaultLimit : Math.Min(limit, MaxLimit);
        var page = await _unitOfWork.ChatMessages.GetForTransportAsync(
            transportId,
            actingUserId,
            clampedLimit,
            before,
            after,
            cancellationToken);

        if (page == null)
        {
            return ServiceResult.BadRequest<ChatMessagesResponse>("Cursor message was not found in this ride match.");
        }

        return ServiceResult.Ok(page);
    }

    public async Task<ServiceResult<MarkChatMessagesReadResponse>> MarkMessagesAsReadAsync(
        Guid transportId,
        Guid actingUserId,
        CancellationToken cancellationToken = default)
    {
        var access = await _unitOfWork.Transports.GetChatAccessInfoAsync(transportId, cancellationToken);
        if (access == null)
        {
            return ServiceResult.NotFound<MarkChatMessagesReadResponse>("Transport match not found.");
        }

        if (!IsParticipant(access, actingUserId))
        {
            return ServiceResult.Forbidden<MarkChatMessagesReadResponse>("You are not a participant of this ride match.");
        }

        var markedCount = await _unitOfWork.ChatMessages.MarkIncomingAsReadAsync(
            transportId,
            actingUserId,
            DateTime.UtcNow,
            cancellationToken);
        if (markedCount > 0)
        {
            await _unitOfWork.SaveChangesAsync(cancellationToken);
        }

        return ServiceResult.Ok(new MarkChatMessagesReadResponse { MarkedCount = markedCount });
    }

    public async Task<ServiceResult<ChatMessageModel>> SendMessageAsync(
        Guid transportId,
        SendChatMessageRequest request,
        Guid actingUserId,
        CancellationToken cancellationToken = default)
    {
        var access = await _unitOfWork.Transports.GetChatAccessInfoAsync(transportId, cancellationToken);
        if (access == null)
        {
            return ServiceResult.NotFound<ChatMessageModel>("Transport match not found.");
        }

        if (!IsParticipant(access, actingUserId))
        {
            return ServiceResult.Forbidden<ChatMessageModel>("You are not a participant of this ride match.");
        }

        var recipientUserId = actingUserId == access.NeedUserId ? access.OfferUserId : access.NeedUserId;
        if (await _unitOfWork.UserBlocks.IsBlockedAsync(recipientUserId, actingUserId, cancellationToken))
        {
            return ServiceResult.Forbidden<ChatMessageModel>("You cannot send messages because this user has blocked you.");
        }

        if (await _unitOfWork.UserBlocks.IsBlockedAsync(actingUserId, recipientUserId, cancellationToken))
        {
            return ServiceResult.Forbidden<ChatMessageModel>("You cannot send messages to a user you have blocked.");
        }

        if (access.Status == ETransportStatus.Denied
            || access.Status == ETransportStatus.Cancelled
            || access.Status == ETransportStatus.Expired
            || access.Status == ETransportStatus.NoShow)
        {
            return ServiceResult.Conflict<ChatMessageModel>(
                $"Cannot send messages on a match in status '{access.Status}'.");
        }

        var sanitized = SanitizeContent(request.Content);
        if (string.IsNullOrWhiteSpace(sanitized))
        {
            return ServiceResult.BadRequest<ChatMessageModel>("Message cannot be empty.");
        }

        if (sanitized.Length > SendChatMessageRequestValidator.MaxMessageLength)
        {
            return ServiceResult.BadRequest<ChatMessageModel>(
                $"Message cannot exceed {SendChatMessageRequestValidator.MaxMessageLength} characters.");
        }

        var entity = new ChatMessage
        {
            TransportId = access.Id,
            SenderId = actingUserId,
            Content = sanitized
        };

        _unitOfWork.ChatMessages.Add(entity);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        var dto = await _unitOfWork.ChatMessages.GetDtoByIdAsync(entity.Id, actingUserId, CancellationToken.None);
        if (dto != null)
        {
            await DeliverChatNotificationsAsync(
                access.Id,
                recipientUserId,
                dto,
                sanitized,
                access.IsNeedAd,
                access.TargetAdId);
        }

        return ServiceResult.Ok(dto!);
    }

    public Task<ConversationsResponse> GetConversationsAsync(
        Guid actingUserId,
        int page = PaginationParams.DefaultPage,
        int pageSize = PaginationParams.DefaultPageSize,
        CancellationToken cancellationToken = default) =>
        _unitOfWork.Transports.GetConversationsPagedAsync(actingUserId, page, pageSize, cancellationToken);

    public async Task<ServiceResult<BroadcastOfferMessageResponse>> BroadcastToOfferAsync(
        Guid offerId,
        SendChatMessageRequest request,
        Guid actingUserId,
        CancellationToken cancellationToken = default)
    {
        var offerInfo = await _unitOfWork.Transports.GetOfferBroadcastInfoAsync(offerId, cancellationToken);
        if (offerInfo == null)
        {
            return ServiceResult.NotFound<BroadcastOfferMessageResponse>("Transport offer not found.");
        }

        if (offerInfo.OwnerUserId != actingUserId)
        {
            return ServiceResult.Forbidden<BroadcastOfferMessageResponse>(
                "Only the ride offer owner can broadcast messages to passengers.");
        }

        var sanitized = SanitizeContent(request.Content);
        if (string.IsNullOrWhiteSpace(sanitized))
        {
            return ServiceResult.BadRequest<BroadcastOfferMessageResponse>("Message cannot be empty.");
        }

        if (sanitized.Length > SendChatMessageRequestValidator.MaxMessageLength)
        {
            return ServiceResult.BadRequest<BroadcastOfferMessageResponse>(
                $"Message cannot exceed {SendChatMessageRequestValidator.MaxMessageLength} characters.");
        }

        var acceptedTargets = await _unitOfWork.Transports.GetAcceptedMatchesForOfferBroadcastAsync(offerId, cancellationToken);
        if (acceptedTargets.Count == 0)
        {
            return ServiceResult.Conflict<BroadcastOfferMessageResponse>(
                "There are no accepted passengers to message on this ride offer.");
        }

        var deliverableTargets = new List<OfferAcceptedMatchBroadcastTarget>(acceptedTargets.Count);
        var skippedBlockedCount = 0;

        foreach (var target in acceptedTargets)
        {
            var isBlockedByPassenger = await _unitOfWork.UserBlocks.IsBlockedAsync(
                target.PassengerUserId,
                actingUserId,
                cancellationToken);
            var hasBlockedPassenger = await _unitOfWork.UserBlocks.IsBlockedAsync(
                actingUserId,
                target.PassengerUserId,
                cancellationToken);

            if (isBlockedByPassenger || hasBlockedPassenger)
            {
                skippedBlockedCount++;
                continue;
            }

            deliverableTargets.Add(target);
        }

        if (deliverableTargets.Count == 0)
        {
            return ServiceResult.Forbidden<BroadcastOfferMessageResponse>(
                "You cannot send messages because the accepted passenger(s) are blocked or have blocked you.");
        }

        var createdEntities = new List<(OfferAcceptedMatchBroadcastTarget Target, ChatMessage Entity)>(deliverableTargets.Count);
        foreach (var target in deliverableTargets)
        {
            var entity = new ChatMessage
            {
                TransportId = target.TransportId,
                SenderId = actingUserId,
                Content = sanitized
            };
            _unitOfWork.ChatMessages.Add(entity);
            createdEntities.Add((target, entity));
        }

        await _unitOfWork.SaveChangesAsync(cancellationToken);

        var createdIds = createdEntities.Select(x => x.Entity.Id).ToArray();
        var dtos = await _unitOfWork.ChatMessages.GetDtosByIdsAsync(createdIds, actingUserId, CancellationToken.None);
        var dtoById = dtos.ToDictionary(d => d.Id);

        var orderedDeliveredDtos = new List<ChatMessageModel>(createdEntities.Count);
        foreach (var (target, entity) in createdEntities)
        {
            if (!dtoById.TryGetValue(entity.Id, out var dto))
            {
                continue;
            }

            orderedDeliveredDtos.Add(dto);
            await DeliverChatNotificationsAsync(
                target.TransportId,
                target.PassengerUserId,
                dto,
                sanitized,
                target.IsNeedAd,
                target.TargetAdId);
        }

        return ServiceResult.Ok(new BroadcastOfferMessageResponse
        {
            OfferId = offerId,
            DeliveredCount = orderedDeliveredDtos.Count,
            SkippedBlockedCount = skippedBlockedCount,
            Messages = orderedDeliveredDtos
        });
    }

    public async Task<ServiceResult> AuthorizeRideChannelAsync(
        Guid transportId,
        Guid actingUserId,
        CancellationToken cancellationToken = default)
    {
        if (transportId == Guid.Empty)
        {
            return ServiceResult.BadRequest("Invalid ride match identifier.");
        }

        var access = await _unitOfWork.Transports.GetChatAccessInfoAsync(transportId, cancellationToken);
        if (access == null)
        {
            return ServiceResult.NotFound("Ride match not found.");
        }

        if (!IsParticipant(access, actingUserId))
        {
            _logger.LogWarning(
                "Rejected unauthorized SignalR JoinRide attempt by user {UserId} for transport {TransportId}.",
                actingUserId,
                transportId);
            return ServiceResult.Forbidden("You are not authorized to join this ride.");
        }

        return ServiceResult.Ok();
    }

    private async Task DeliverChatNotificationsAsync(
        Guid transportId,
        Guid recipientUserId,
        ChatMessageModel dto,
        string sanitizedContent,
        bool isNeedAd,
        Guid targetAdId)
    {
        var broadcastDto = new ChatMessageModel
        {
            Id = dto.Id,
            TransportId = dto.TransportId,
            SenderId = dto.SenderId,
            SenderName = dto.SenderName,
            Content = dto.Content,
            CreatedAt = dto.CreatedAt,
            ReadAt = dto.ReadAt,
            IsOwnMessage = false
        };
        try
        {
            await _realtimeNotifier.NotifyChatMessageReceivedAsync(transportId, broadcastDto, CancellationToken.None);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(
                ex,
                "Failed to broadcast realtime chat message {MessageId} for transport {TransportId}.",
                dto.Id,
                transportId);
        }

        var preview = sanitizedContent.Length <= 120 ? sanitizedContent : $"{sanitizedContent[..117]}...";
        var linkUrl = BuildChatNotificationLinkUrl(isNeedAd, targetAdId, transportId);
        var templateParams = new Dictionary<string, string>
        {
            ["preview"] = preview
        };
        if (!string.IsNullOrWhiteSpace(dto.SenderName))
        {
            templateParams["senderName"] = dto.SenderName.Trim();
        }
        var chatTemplate = new NotificationTemplate(NotificationContentKey.ChatMessageReceived, templateParams);

        try
        {
            await _notificationService.NotifyTemplatedAsync(
                recipientUserId,
                ENotificationType.ChatMessageReceived,
                chatTemplate,
                linkUrl,
                transportId,
                CancellationToken.None);
        }
        catch (Exception ex)
        {
            _unitOfWork.ClearChangeTracker();
            _logger.LogWarning(
                ex,
                "Failed to send chat notification for message {MessageId} on transport {TransportId} to user {RecipientUserId}.",
                dto.Id,
                transportId,
                recipientUserId);
        }
    }

    private static string BuildChatNotificationLinkUrl(bool isNeedAd, Guid targetAdId, Guid transportId) =>
        isNeedAd
            ? $"/transportneeds/{targetAdId}?openChat={transportId}"
            : $"/transportoffers/{targetAdId}?openChat={transportId}";

    private static bool IsParticipant(TransportChatAccessInfo access, Guid userId) =>
        access.NeedUserId == userId || access.OfferUserId == userId;

    private static string SanitizeContent(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return string.Empty;
        }

        var normalized = raw.Replace("\r\n", "\n").Replace('\r', '\n');
        var sb = new StringBuilder(normalized.Length);
        foreach (var ch in normalized)
        {
            if (ch == '\n' || !char.IsControl(ch))
            {
                sb.Append(ch);
            }
        }

        return sb.ToString().Trim();
    }
}
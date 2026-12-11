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

        var dto = await _unitOfWork.ChatMessages.GetDtoByIdAsync(entity.Id, actingUserId, cancellationToken);

        var broadcastDto = new ChatMessageModel
        {
            Id = dto!.Id,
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
            await _realtimeNotifier.NotifyChatMessageReceivedAsync(access.Id, broadcastDto, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(
                ex,
                "Failed to broadcast realtime chat message {MessageId} for transport {TransportId}.",
                dto.Id,
                access.Id);
        }

        var preview = sanitized.Length <= 120 ? sanitized : $"{sanitized[..117]}...";
        var linkUrl = access.IsNeedAd
            ? $"/transportneeds/{access.TargetAdId}"
            : $"/transportoffers/{access.TargetAdId}";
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
                access.Id,
                cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _unitOfWork.ClearChangeTracker();
            _logger.LogWarning(
                ex,
                "Failed to send chat notification for message {MessageId} on transport {TransportId} to user {RecipientUserId}.",
                dto.Id,
                access.Id,
                recipientUserId);
        }

        return ServiceResult.Ok(dto!);
    }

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
using System.Text;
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

    public ChatService(IUnitOfWork unitOfWork, INotificationService notificationService)
    {
        _unitOfWork = unitOfWork;
        _notificationService = notificationService;
    }

    public async Task<TransportActionResult<IReadOnlyList<ChatMessageModel>>> GetMessagesAsync(
        Guid transportId,
        Guid actingUserId,
        int limit = DefaultLimit,
        CancellationToken cancellationToken = default)
    {
        var access = await _unitOfWork.Transports.GetChatAccessInfoAsync(transportId, cancellationToken);
        if (access == null)
        {
            return TransportActionResult.NotFound<IReadOnlyList<ChatMessageModel>>("Transport match not found.");
        }

        if (!IsParticipant(access, actingUserId))
        {
            return TransportActionResult.Forbidden<IReadOnlyList<ChatMessageModel>>("You are not a participant of this ride match.");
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

        var clampedLimit = limit <= 0 ? DefaultLimit : Math.Min(limit, MaxLimit);
        var messages = await _unitOfWork.ChatMessages.GetForTransportAsync(
            transportId,
            actingUserId,
            clampedLimit,
            cancellationToken);

        return TransportActionResult.Ok(messages);
    }

    public async Task<TransportActionResult<ChatMessageModel>> SendMessageAsync(
        Guid transportId,
        SendChatMessageRequest request,
        Guid actingUserId,
        CancellationToken cancellationToken = default)
    {
        var access = await _unitOfWork.Transports.GetChatAccessInfoAsync(transportId, cancellationToken);
        if (access == null)
        {
            return TransportActionResult.NotFound<ChatMessageModel>("Transport match not found.");
        }

        if (!IsParticipant(access, actingUserId))
        {
            return TransportActionResult.Forbidden<ChatMessageModel>("You are not a participant of this ride match.");
        }

        if (access.Status == ETransportStatus.Denied || access.Status == ETransportStatus.Cancelled)
        {
            return TransportActionResult.Conflict<ChatMessageModel>(
                $"Cannot send messages on a match in status '{access.Status}'.");
        }

        var sanitized = SanitizeContent(request.Content);
        if (string.IsNullOrWhiteSpace(sanitized))
        {
            return TransportActionResult.BadRequest<ChatMessageModel>("Message cannot be empty.");
        }

        if (sanitized.Length > SendChatMessageRequestValidator.MaxMessageLength)
        {
            return TransportActionResult.BadRequest<ChatMessageModel>(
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

        var recipientUserId = actingUserId == access.NeedUserId ? access.OfferUserId : access.NeedUserId;
        var senderLabel = string.IsNullOrWhiteSpace(dto?.SenderName) ? "Ride participant" : dto.SenderName;
        var preview = sanitized.Length <= 120 ? sanitized : $"{sanitized[..117]}...";
        var linkUrl = access.IsNeedAd
            ? $"/transportneeds/{access.TargetAdId}"
            : $"/transportoffers/{access.TargetAdId}";

        await _notificationService.NotifyAsync(
            recipientUserId,
            ENotificationType.ChatMessageReceived,
            $"New message from {senderLabel}",
            preview,
            linkUrl,
            access.Id,
            cancellationToken);

        return TransportActionResult.Ok(dto!);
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
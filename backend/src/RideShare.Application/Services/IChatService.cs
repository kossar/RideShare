using RideShare.Application.DTOs.Transport;

namespace RideShare.Application.Services;

public interface IChatService
{
    Task<TransportActionResult<IReadOnlyList<ChatMessageModel>>> GetMessagesAsync(
        Guid transportId,
        Guid actingUserId,
        int limit = 100,
        CancellationToken cancellationToken = default);

    Task<TransportActionResult<ChatMessageModel>> SendMessageAsync(
        Guid transportId,
        SendChatMessageRequest request,
        Guid actingUserId,
        CancellationToken cancellationToken = default);
}
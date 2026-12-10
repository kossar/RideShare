using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Transport;

namespace RideShare.Application.Services;

public interface IChatService
{
    Task<ServiceResult<IReadOnlyList<ChatMessageModel>>> GetMessagesAsync(
        Guid transportId,
        Guid actingUserId,
        int limit = 100,
        CancellationToken cancellationToken = default);

    Task<ServiceResult<MarkChatMessagesReadResponse>> MarkMessagesAsReadAsync(
        Guid transportId,
        Guid actingUserId,
        CancellationToken cancellationToken = default);

    Task<ServiceResult<ChatMessageModel>> SendMessageAsync(
        Guid transportId,
        SendChatMessageRequest request,
        Guid actingUserId,
        CancellationToken cancellationToken = default);
}
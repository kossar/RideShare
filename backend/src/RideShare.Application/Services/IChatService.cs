using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Transport;

namespace RideShare.Application.Services;

public interface IChatService
{
    Task<ServiceResult<ChatMessagesResponse>> GetMessagesAsync(
        Guid transportId,
        Guid actingUserId,
        int limit = 100,
        Guid? before = null,
        Guid? after = null,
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

    Task<ConversationsResponse> GetConversationsAsync(
        Guid actingUserId,
        int page = DTOs.Common.PaginationParams.DefaultPage,
        int pageSize = DTOs.Common.PaginationParams.DefaultPageSize,
        CancellationToken cancellationToken = default);

    Task<ServiceResult<BroadcastOfferMessageResponse>> BroadcastToOfferAsync(
        Guid offerId,
        SendChatMessageRequest request,
        Guid actingUserId,
        CancellationToken cancellationToken = default);

    Task<ServiceResult> AuthorizeRideChannelAsync(
        Guid transportId,
        Guid actingUserId,
        CancellationToken cancellationToken = default);
}
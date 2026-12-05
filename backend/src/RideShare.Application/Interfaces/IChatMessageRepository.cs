using RideShare.Application.DTOs.Transport;
using RideShare.Domain.Entities;

namespace RideShare.Application.Interfaces;

public interface IChatMessageRepository
{
    Task<IReadOnlyList<ChatMessageModel>> GetForTransportAsync(
        Guid transportId,
        Guid viewerUserId,
        int limit,
        CancellationToken cancellationToken = default);

    Task<ChatMessageModel?> GetDtoByIdAsync(
        Guid messageId,
        Guid viewerUserId,
        CancellationToken cancellationToken = default);

    Task<int> MarkIncomingAsReadAsync(
        Guid transportId,
        Guid readerUserId,
        DateTime readAtUtc,
        CancellationToken cancellationToken = default);

    ChatMessage Add(ChatMessage message);
}
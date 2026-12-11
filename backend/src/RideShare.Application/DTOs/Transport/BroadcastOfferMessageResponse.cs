namespace RideShare.Application.DTOs.Transport;

public class BroadcastOfferMessageResponse
{
    public Guid OfferId { get; init; }
    public int DeliveredCount { get; init; }
    public int SkippedBlockedCount { get; init; }
    public IReadOnlyList<ChatMessageModel> Messages { get; init; } = Array.Empty<ChatMessageModel>();
}
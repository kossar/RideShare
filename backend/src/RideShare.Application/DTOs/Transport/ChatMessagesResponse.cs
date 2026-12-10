namespace RideShare.Application.DTOs.Transport;

public class ChatMessagesResponse
{
    public IReadOnlyList<ChatMessageModel> Items { get; init; } = Array.Empty<ChatMessageModel>();
    public bool HasMore { get; init; }
    public Guid? OldestMessageId { get; init; }
    public Guid? NewestMessageId { get; init; }
}
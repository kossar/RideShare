namespace RideShare.Application.DTOs.Transport;

public class ChatMessageModel
{
    public Guid Id { get; set; }
    public Guid TransportId { get; set; }
    public Guid SenderId { get; set; }
    public string SenderName { get; set; } = default!;
    public string Content { get; set; } = default!;
    public DateTime CreatedAt { get; set; }
    public DateTime? ReadAt { get; set; }
    public bool IsOwnMessage { get; set; }
}
using RideShare.Domain.Common;
using RideShare.Domain.Identity;

namespace RideShare.Domain.Entities;

public class ChatMessage : DomainEntity
{
    public Guid TransportId { get; set; }
    public Transport? Transport { get; set; }
    public Guid SenderId { get; set; }
    public User? Sender { get; set; }
    public string Content { get; set; } = default!;
    public DateTime? ReadAt { get; set; }
}
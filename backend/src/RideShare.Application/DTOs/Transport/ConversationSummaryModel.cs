using RideShare.Application.Common;
using RideShare.Domain.Enums;

namespace RideShare.Application.DTOs.Transport;

public class ConversationSummaryModel
{
    public Guid TransportId { get; set; }
    public Guid TargetAdId { get; set; }

    [OpenApiStringEnum("Need", "Offer")]
    public string TargetAdType { get; set; } = default!;

    [OpenApiStringEnum("Passenger", "Driver")]
    public string Role { get; set; } = default!;

    [OpenApiStringEnum(typeof(ETransportStatus))]
    public string MatchStatus { get; set; } = default!;

    public string OriginCity { get; set; } = default!;
    public string DestinationCity { get; set; } = default!;
    public DateTime StartAt { get; set; }
    public Guid CounterpartUserId { get; set; }
    public string? CounterpartName { get; set; }
    public string? LastMessagePreview { get; set; }
    public DateTime? LastMessageAt { get; set; }
    public Guid? LastMessageSenderId { get; set; }
    public DateTime LastActivityAt { get; set; }
    public int UnreadCount { get; set; }
    public bool IsReadOnly { get; set; }
    public bool IsBlocked { get; set; }
    public DateTime MatchCreatedAt { get; set; }
}
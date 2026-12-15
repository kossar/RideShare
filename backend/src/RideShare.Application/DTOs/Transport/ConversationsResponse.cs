using RideShare.Application.DTOs.Common;

namespace RideShare.Application.DTOs.Transport;

public class ConversationsResponse : PagedResult<ConversationSummaryModel>
{
    public int TotalUnreadCount { get; init; }
}
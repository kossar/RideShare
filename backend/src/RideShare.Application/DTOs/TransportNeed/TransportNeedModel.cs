using RideShare.Application.DTOs.Ad;

namespace RideShare.Application.DTOs.TransportNeed;

public class TransportNeedModel : CreateUpdateTransportNeedModel
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public Guid? ScheduleId { get; set; }
    public DateTime CreatedAt { get; set; }
    public bool IsOwner { get; set; }
    public bool ContactUnlocked { get; set; }
    public int ActiveMatchCount { get; set; }
    public PosterContactModel? Poster { get; set; }
}
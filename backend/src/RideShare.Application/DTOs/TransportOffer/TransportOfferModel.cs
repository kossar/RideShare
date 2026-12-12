using RideShare.Application.DTOs.Ad;

namespace RideShare.Application.DTOs.TransportOffer;

public class TransportOfferModel : CreateUpdateTransportOfferModel
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public Guid? ScheduleId { get; set; }
    public DateTime CreatedAt { get; set; }
    public bool IsOwner { get; set; }
    public bool ContactUnlocked { get; set; }
    public int RemainingSeatCount { get; set; }
    public List<int>? LegRemainingSeatCounts { get; set; }
    public int ActiveMatchCount { get; set; }
    public PosterContactModel? Poster { get; set; }
}
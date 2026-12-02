using RideShare.Domain.Common;

namespace RideShare.Domain.Entities;

public class Schedule : DomainEntity
{
    public string Name { get; set; } = default!;

    public ICollection<TransportNeed>? TransportNeeds { get; set; }
    public ICollection<TransportOffer>? TransportOffers { get; set; }
}
using RideShare.Domain.Common;
using RideShare.Domain.Identity;

namespace RideShare.Domain.Entities;

public class Vehicle : DomainEntity
{
    public Guid UserId { get; set; }
    public User? User { get; set; }
    public string? Make { get; set; }
    public string? Model { get; set; }
    public string? Color { get; set; }
    public int? DefaultSeatCount { get; set; }
    public string Number { get; set; } = default!;
    public bool IsSnapshot { get; set; }

    public ICollection<TransportOffer>? TransportOffers { get; set; }
}
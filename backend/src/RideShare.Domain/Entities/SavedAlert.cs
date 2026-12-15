using RideShare.Domain.Common;
using RideShare.Domain.Enums;
using RideShare.Domain.Identity;

namespace RideShare.Domain.Entities;

public class SavedAlert : DomainEntity, IRidePreferences
{
    public Guid UserId { get; set; }
    public User? User { get; set; }
    public EAlertAdType AdType { get; set; }
    public string? OriginCity { get; set; }
    public string? DestinationCity { get; set; }
    public DateTime? FromDate { get; set; }
    public DateTime? ToDate { get; set; }
    public bool IsToDateWholeDay { get; set; }
    public decimal? MaxPrice { get; set; }
    public int? MinSeats { get; set; }
    public ELuggageSize? LuggageSize { get; set; }
    public bool? PetsAllowed { get; set; }
    public bool? SmokingAllowed { get; set; }
    public bool? FlexiblePickup { get; set; }
    public bool IsActive { get; set; } = true;
}
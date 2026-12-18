using System.ComponentModel.DataAnnotations;

namespace RideShare.Application.DTOs.TransportOffer;

public class ConfirmedPassengerModel
{
    public Guid UserId { get; set; }
    public string FirstName { get; set; } = string.Empty;

    [DataType(DataType.Url)]
    public string? AvatarUrl { get; set; }
    public bool EmailConfirmed { get; set; }
    public double? AverageRating { get; set; }
    public int ReviewCount { get; set; }
    public int PersonCount { get; set; }
    public string PickupCity { get; set; } = string.Empty;
    public string DropoffCity { get; set; } = string.Empty;
}
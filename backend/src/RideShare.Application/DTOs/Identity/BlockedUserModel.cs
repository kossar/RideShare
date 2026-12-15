namespace RideShare.Application.DTOs.Identity;

public class BlockedUserModel
{
    public Guid Id { get; set; }
    public Guid BlockedUserId { get; set; }
    public string FirstName { get; set; } = default!;
    public string LastName { get; set; } = default!;
    public DateTime CreatedAt { get; set; }
    public bool HasUpcomingAcceptedRide { get; set; }
}
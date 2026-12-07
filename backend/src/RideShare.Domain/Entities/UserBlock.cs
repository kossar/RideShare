using RideShare.Domain.Common;
using RideShare.Domain.Identity;

namespace RideShare.Domain.Entities;

public class UserBlock : DomainEntity
{
    public Guid BlockerId { get; set; }
    public User? Blocker { get; set; }
    public Guid BlockedUserId { get; set; }
    public User? BlockedUser { get; set; }
}
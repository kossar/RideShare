using Microsoft.AspNetCore.Identity;

namespace RideShare.Domain.Identity;

public class UserRole : IdentityUserRole<Guid>
{
    public User? User { get; set; }
    public Role? Role { get; set; }
}
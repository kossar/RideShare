using Microsoft.AspNetCore.Identity;

namespace RideShare.Domain.Identity;

public class Role : IdentityRole<Guid>
{
    public Role()
    {
    }

    public Role(string roleName) : base(roleName)
    {
    }

    public string DisplayName { get; set; } = default!;
    public bool IsDeleted { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? ModifiedAt { get; set; }
    public DateTime? DeletedAt { get; set; }

    public ICollection<UserRole>? UserRoles { get; set; }
}
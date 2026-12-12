using RideShare.Domain.Identity;

namespace RideShare.Domain.Common;

public interface IUserOwned
{
    Guid UserId { get; set; }
    User? User { get; set; }
}
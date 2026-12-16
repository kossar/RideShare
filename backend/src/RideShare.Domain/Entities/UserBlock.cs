using RideShare.Domain.Common;
using RideShare.Domain.Identity;

namespace RideShare.Domain.Entities;

public class UserBlock : DomainEntity
{
    public Guid BlockerId { get; private set; }
    public User? Blocker { get; set; }
    public Guid BlockedUserId { get; private set; }
    public User? BlockedUser { get; set; }

    private UserBlock()
    {
    }

    public UserBlock(Guid blockerId, Guid blockedUserId)
    {
        if (blockerId == Guid.Empty)
        {
            throw new ArgumentException("BlockerId cannot be empty.", nameof(blockerId));
        }

        if (blockedUserId == Guid.Empty)
        {
            throw new ArgumentException("BlockedUserId cannot be empty.", nameof(blockedUserId));
        }

        if (blockerId == blockedUserId)
        {
            throw new ArgumentException("A user cannot block themselves.", nameof(blockedUserId));
        }

        BlockerId = blockerId;
        BlockedUserId = blockedUserId;
    }

    public static UserBlock Create(Guid blockerId, Guid blockedUserId) => new(blockerId, blockedUserId);
}
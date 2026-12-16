namespace RideShare.Domain.Common;

public interface ISnapshotEntity<out TSelf> where TSelf : DomainEntity, ISnapshotEntity<TSelf>
{
    Guid UserId { get; }
    bool IsSnapshot { get; set; }
    TSelf CreateSnapshotCopyForUser(Guid userId);
}
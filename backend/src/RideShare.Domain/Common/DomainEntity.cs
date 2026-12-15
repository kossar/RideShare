namespace RideShare.Domain.Common;

public abstract class DomainEntity
{
    public Guid Id { get; set; }
    public bool IsDeleted { get; private set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? ModifiedAt { get; set; }
    public DateTime? DeletedAt { get; private set; }

    public void SoftDelete(DateTime utcNow)
    {
        if (IsDeleted)
        {
            return;
        }

        IsDeleted = true;
        DeletedAt = DateTime.SpecifyKind(utcNow, DateTimeKind.Utc);
    }
}
using RideShare.Domain.Common;
using RideShare.Domain.Identity;

namespace RideShare.Domain.Entities;

public class Review : DomainEntity
{
    public Guid ReviewerId { get; set; }
    public User? Reviewer { get; set; }
    public Guid RevieweeId { get; set; }
    public User? Reviewee { get; set; }
    public Guid TransportId { get; set; }
    public Transport? Transport { get; set; }
    public int Rating { get; set; }
    public string? Comment { get; set; }
    public bool IsPublished { get; private set; }
    public DateTime? PublishedAt { get; private set; }
    public bool IsModerated { get; private set; }
    public DateTime? ModeratedAt { get; private set; }
    public Guid? ModeratedByUserId { get; private set; }

    public void Publish(DateTime publishedAtUtc)
    {
        if (IsPublished)
        {
            return;
        }

        IsPublished = true;
        PublishedAt = publishedAtUtc;
    }

    public void ModerateRemoval(DateTime utcNow, Guid? moderatedByUserId = null)
    {
        var normalizedUtc = DateTime.SpecifyKind(utcNow, DateTimeKind.Utc);
        if (!IsModerated)
        {
            IsModerated = true;
            ModeratedAt = normalizedUtc;
            if (moderatedByUserId.HasValue && moderatedByUserId.Value != Guid.Empty)
            {
                ModeratedByUserId = moderatedByUserId.Value;
            }
        }

        SoftDelete(normalizedUtc);
    }
}
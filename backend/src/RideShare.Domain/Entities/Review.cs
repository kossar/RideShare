using RideShare.Domain.Common;
using RideShare.Domain.Identity;

namespace RideShare.Domain.Entities;

public class Review : DomainEntity
{
    public const int MinRating = 1;
    public const int MaxRating = 5;

    public Guid ReviewerId { get; private set; }
    public User? Reviewer { get; set; }
    public Guid RevieweeId { get; private set; }
    public User? Reviewee { get; set; }
    public Guid TransportId { get; private set; }
    public Transport? Transport { get; set; }
    public int Rating { get; private set; }
    public string? Comment { get; private set; }
    public bool IsPublished { get; private set; }
    public DateTime? PublishedAt { get; private set; }
    public bool IsModerated { get; private set; }
    public DateTime? ModeratedAt { get; private set; }
    public Guid? ModeratedByUserId { get; private set; }

    private Review()
    {
    }

    public Review(Guid reviewerId, Guid revieweeId, Guid transportId, int rating, string? comment = null)
    {
        if (reviewerId == Guid.Empty)
        {
            throw new ArgumentException("ReviewerId cannot be empty.", nameof(reviewerId));
        }

        if (revieweeId == Guid.Empty)
        {
            throw new ArgumentException("RevieweeId cannot be empty.", nameof(revieweeId));
        }

        if (reviewerId == revieweeId)
        {
            throw new ArgumentException("Reviewer cannot review themselves.", nameof(revieweeId));
        }

        if (transportId == Guid.Empty)
        {
            throw new ArgumentException("TransportId cannot be empty.", nameof(transportId));
        }

        if (rating is < MinRating or > MaxRating)
        {
            throw new ArgumentOutOfRangeException(
                nameof(rating),
                rating,
                $"Rating must be between {MinRating} and {MaxRating}.");
        }

        ReviewerId = reviewerId;
        RevieweeId = revieweeId;
        TransportId = transportId;
        Rating = rating;
        Comment = string.IsNullOrWhiteSpace(comment) ? null : comment.Trim();
    }

    public static Review Create(Guid reviewerId, Guid revieweeId, Guid transportId, int rating, string? comment = null) =>
        new(reviewerId, revieweeId, transportId, rating, comment);

    public void Publish(DateTime publishedAtUtc)
    {
        if (IsPublished)
        {
            return;
        }

        IsPublished = true;
        PublishedAt = DateTime.SpecifyKind(publishedAtUtc, DateTimeKind.Utc);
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
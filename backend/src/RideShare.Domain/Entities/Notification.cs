using RideShare.Domain.Common;
using RideShare.Domain.Enums;
using RideShare.Domain.Identity;

namespace RideShare.Domain.Entities;

public class Notification : DomainEntity
{
    public Guid UserId { get; set; }
    public User? User { get; set; }
    public ENotificationType Type { get; set; }
    public string Title { get; set; } = default!;
    public string Body { get; set; } = default!;
    public string? TemplateKey { get; set; }
    public string? TemplateParamsJson { get; set; }
    public string? LinkUrl { get; set; }
    public Guid? RelatedTransportId { get; set; }
    public DateTime? ReadAt { get; set; }
}
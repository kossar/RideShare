using RideShare.Application.Common;
using RideShare.Domain.Enums;

namespace RideShare.Application.DTOs.Notification;

public class NotificationModel
{
    public Guid Id { get; set; }

    [OpenApiStringEnum(typeof(ENotificationType))]
    public string Type { get; set; } = default!;
    public string Title { get; set; } = default!;
    public string Body { get; set; } = default!;
    public string? TemplateKey { get; set; }
    public Dictionary<string, string>? TemplateParams { get; set; }
    public string? LinkUrl { get; set; }
    public Guid? RelatedTransportId { get; set; }
    public bool IsRead { get; set; }
    public DateTime? ReadAt { get; set; }
    public DateTime CreatedAt { get; set; }
}
using RideShare.Application.Common;
using RideShare.Domain.Enums;

namespace RideShare.Application.DTOs.Alert;

public class SavedAlertModel
{
    public Guid Id { get; set; }

    [OpenApiStringEnum(typeof(EAlertAdType))]
    public string AdType { get; set; } = default!;
    public string? OriginCity { get; set; }
    public string? DestinationCity { get; set; }
    public DateTime? FromDate { get; set; }
    public DateTime? ToDate { get; set; }
    public decimal? MaxPrice { get; set; }
    public int? MinSeats { get; set; }
    public bool IsActive { get; set; }
    public DateTime CreatedAt { get; set; }
}
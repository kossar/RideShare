using System.ComponentModel.DataAnnotations;
using RideShare.Application.Common;
using RideShare.Application.DTOs.Common;
using RideShare.Domain.Enums;

namespace RideShare.Application.DTOs.Transport;

public class TransportSuggestionsQuery : PagedQueryParams
{
    [Required]
    [QueryParamName("adType")]
    [OpenApiStringEnum("Need", "Offer")]
    public string? AdType { get; set; }

    [Required]
    [QueryParamName("adId")]
    public Guid AdId { get; set; }

    public EAlertAdType ParseAdType() =>
        string.Equals(AdType?.Trim(), "Need", StringComparison.OrdinalIgnoreCase)
            ? EAlertAdType.Need
            : EAlertAdType.Offer;
}
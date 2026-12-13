using RideShare.Application.Common;
using RideShare.Application.DTOs.Common;

namespace RideShare.Application.DTOs.Ad;

public class MyAdsQueryParams : PagedQueryParams
{
    [QueryParamName("status")]
    [OpenApiStringEnum("active", "past", "all")]
    public string? Status { get; set; }
}
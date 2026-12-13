using RideShare.Application.Common;
using RideShare.Application.DTOs.Common;
using RideShare.Domain.Enums;

namespace RideShare.Application.DTOs.Moderation;

public class GetReportsQuery : PagedQueryParams
{
    [QueryParamName("status")]
    [OpenApiStringEnum(typeof(EReportStatus))]
    public string? Status { get; set; }

    [QueryParamName("category")]
    [OpenApiStringEnum(typeof(EReportCategory))]
    public string? Category { get; set; }
}
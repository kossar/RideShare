using System.ComponentModel;
using RideShare.Application.Common;
using RideShare.Application.DTOs.Common;
using RideShare.Application.Helpers;

namespace RideShare.Application.DTOs.Transport;

public class ScheduleQueryParams : PagedQueryParams
{
    [QueryParamName("includePast")]
    [DefaultValue(false)]
    public bool IncludePast { get; set; }

    [QueryParamName("timeframe")]
    [OpenApiStringEnum("upcoming", "past", "all")]
    public string? Timeframe { get; set; }

    [QueryParamName("role")]
    [OpenApiStringEnum("Passenger", "Driver")]
    public string? Role { get; set; }

    [QueryParamName("status")]
    [OpenApiStringEnum("Open", "Submitted", "Accepted", "Denied", "Completed", "Cancelled", "NoShow", "Expired", "CancelledOrDenied")]
    public string? Status { get; set; }

    [QueryParamName("needsReview")]
    [DefaultValue(false)]
    public bool NeedsReview { get; set; }

    [QueryParamName("needsAction")]
    [DefaultValue(false)]
    public bool NeedsAction { get; set; }

    public ScheduleTimeframeFilter? ParseTimeframe() =>
        EnumParsingHelper.ParseOptionalNamed<ScheduleTimeframeFilter>(Timeframe);

    public ScheduleRoleFilter? ParseRole() =>
        EnumParsingHelper.ParseOptionalNamed<ScheduleRoleFilter>(Role);

    public ScheduleStatusFilter? ParseStatus() =>
        EnumParsingHelper.ParseOptionalNamed<ScheduleStatusFilter>(Status);
}
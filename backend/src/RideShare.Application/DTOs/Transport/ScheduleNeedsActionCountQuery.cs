using RideShare.Application.Common;
using RideShare.Application.Helpers;

namespace RideShare.Application.DTOs.Transport;

public class ScheduleNeedsActionCountQuery
{
    [QueryParamName("role")]
    [OpenApiStringEnum("Passenger", "Driver")]
    public string? Role { get; set; }

    public ScheduleRoleFilter? ParseRole() =>
        EnumParsingHelper.ParseOptionalNamed<ScheduleRoleFilter>(Role);
}
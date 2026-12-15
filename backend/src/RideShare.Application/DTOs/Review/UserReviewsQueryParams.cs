using RideShare.Application.Common;
using RideShare.Application.DTOs.Common;
using RideShare.Application.Helpers;

namespace RideShare.Application.DTOs.Review;

public class UserReviewsQueryParams : PagedQueryParams
{
    [QueryParamName("role")]
    [OpenApiStringEnum("Driver", "Passenger")]
    public string? Role { get; set; }

    public ReviewRoleFilter? ParseRole() =>
        EnumParsingHelper.ParseOptionalNamed<ReviewRoleFilter>(Role);
}
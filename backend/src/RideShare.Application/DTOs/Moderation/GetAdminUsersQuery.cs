using RideShare.Application.Common;
using RideShare.Application.DTOs.Common;

namespace RideShare.Application.DTOs.Moderation;

public class GetAdminUsersQuery : PagedQueryParams
{
    [QueryParamName("search")]
    public string? Search { get; set; }
}
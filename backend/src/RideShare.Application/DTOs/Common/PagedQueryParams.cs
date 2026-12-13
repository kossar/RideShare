using System.ComponentModel;
using RideShare.Application.Common;

namespace RideShare.Application.DTOs.Common;

public class PagedQueryParams
{
    [QueryParamName("page")]
    [DefaultValue(PaginationParams.DefaultPage)]
    public int Page { get; set; } = PaginationParams.DefaultPage;

    [QueryParamName("pageSize")]
    [DefaultValue(PaginationParams.DefaultPageSize)]
    public int PageSize { get; set; } = PaginationParams.DefaultPageSize;
}
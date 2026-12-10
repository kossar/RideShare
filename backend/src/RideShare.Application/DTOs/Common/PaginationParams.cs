namespace RideShare.Application.DTOs.Common;

public static class PaginationParams
{
    public const int DefaultPage = 1;
    public const int DefaultPageSize = 20;
    public const int MaxPageSize = 100;

    public const int MinLatestCount = 1;
    public const int DefaultLatestCount = 10;
    public const int MaxLatestCount = 50;

    public static (int Page, int PageSize) Normalize(int page, int pageSize)
    {
        var normalizedPageSize = NormalizePageSize(pageSize);
        var maxPage = GetMaxPage(normalizedPageSize);
        var normalizedPage = page < 1
            ? DefaultPage
            : Math.Min(page, maxPage);

        return (normalizedPage, normalizedPageSize);
    }

    public static int GetMaxPage(int pageSize)
    {
        var normalizedPageSize = NormalizePageSize(pageSize);
        return normalizedPageSize == 1
            ? int.MaxValue
            : (int.MaxValue / normalizedPageSize) + 1;
    }

    public static int CalculateSkip(int page, int pageSize)
    {
        var (normalizedPage, normalizedPageSize) = Normalize(page, pageSize);
        return checked((normalizedPage - 1) * normalizedPageSize);
    }

    public static PagedResult<T> EmptyResult<T>(int page, int pageSize, int totalCount = 0)
    {
        var (normalizedPage, normalizedPageSize) = Normalize(page, pageSize);
        return new PagedResult<T>
        {
            Items = Array.Empty<T>(),
            Page = normalizedPage,
            PageSize = normalizedPageSize,
            TotalCount = totalCount
        };
    }

    public static int ClampLatestCount(int count)
    {
        if (count <= 0)
        {
            return DefaultLatestCount;
        }

        return Math.Clamp(count, MinLatestCount, MaxLatestCount);
    }

    private static int NormalizePageSize(int pageSize)
    {
        return pageSize <= 0
            ? DefaultPageSize
            : Math.Min(pageSize, MaxPageSize);
    }
}
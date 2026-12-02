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
        var normalizedPage = page < 1 ? DefaultPage : page;
        var normalizedPageSize = pageSize <= 0
            ? DefaultPageSize
            : Math.Min(pageSize, MaxPageSize);

        return (normalizedPage, normalizedPageSize);
    }

    public static int ClampLatestCount(int count)
    {
        if (count <= 0)
        {
            return DefaultLatestCount;
        }

        return Math.Clamp(count, MinLatestCount, MaxLatestCount);
    }
}
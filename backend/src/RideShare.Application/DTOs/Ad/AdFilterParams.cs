namespace RideShare.Application.DTOs.Ad;

public class AdFilterParams
{
    public string? OriginCity { get; set; }
    public string? DestinationCity { get; set; }
    public DateTime? FromDate { get; set; }
    public DateTime? ToDate { get; set; }
    public decimal? MaxPrice { get; set; }
    public int? MinSeats { get; set; }
    public string? SortBy { get; set; }

    public static DateTime ToUtc(DateTime value) => value.Kind switch
    {
        DateTimeKind.Utc => value,
        DateTimeKind.Local => value.ToUniversalTime(),
        _ => DateTime.SpecifyKind(value, DateTimeKind.Utc)
    };
}
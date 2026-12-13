namespace RideShare.Application.Common;

public class FrontendOptions
{
    public const string SectionName = "Frontend";
    public const string DefaultBaseUrl = "https://rideshare.ee";

    public string? BaseUrl { get; set; }
}
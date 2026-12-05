namespace RideShare.Infrastructure.Services;

public class EmailOptions
{
    public const string SectionName = "Email";

    public string Provider { get; set; } = "Console";
    public string? SmtpHost { get; set; }
    public int SmtpPort { get; set; } = 587;
    public string? SmtpUsername { get; set; }
    public string? SmtpPassword { get; set; }
    public bool UseSsl { get; set; } = true;
    public string FromEmail { get; set; } = "noreply@rideshare.ee";
    public string FromName { get; set; } = "Tahan Küüti";
}
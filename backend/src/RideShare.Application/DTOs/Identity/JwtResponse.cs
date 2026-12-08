namespace RideShare.Application.DTOs.Identity;

public class JwtResponse
{
    public string Token { get; set; } = default!;
    public string RefreshToken { get; set; } = default!;
    public DateTime ExpiresAt { get; set; }
    public string Firstname { get; set; } = default!;
    public string Lastname { get; set; } = default!;
}
namespace RideShare.Application.DTOs.Identity;

public class ConfirmEmailRequest
{
    public string Email { get; set; } = default!;
    public string Token { get; set; } = default!;
}
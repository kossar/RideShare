namespace RideShare.Application.DTOs.Identity;

public class ChangePasswordRequest
{
    public string CurrentPassword { get; set; } = default!;
    public string NewPassword { get; set; } = default!;
    public string ConfirmNewPassword { get; set; } = default!;
    public string? DeviceName { get; set; }
}
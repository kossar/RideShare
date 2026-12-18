using System.ComponentModel.DataAnnotations;

namespace RideShare.Application.DTOs.Identity;

public class AvatarResponse
{
    [DataType(DataType.Url)]
    public string AvatarUrl { get; set; } = default!;
}
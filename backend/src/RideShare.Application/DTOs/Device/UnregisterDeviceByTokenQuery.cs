using System.ComponentModel.DataAnnotations;
using RideShare.Application.Common;

namespace RideShare.Application.DTOs.Device;

public class UnregisterDeviceByTokenQuery
{
    [Required]
    [QueryParamName("pushToken")]
    public string? PushToken { get; set; }
}
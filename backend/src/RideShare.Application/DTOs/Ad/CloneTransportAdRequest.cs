namespace RideShare.Application.DTOs.Ad;

public class CloneTransportAdRequest
{
    public DateTime StartAt { get; set; }
    public bool ReverseRoute { get; set; }
    public bool CopyStopLocations { get; set; } = true;
}
namespace RideShare.Application.DTOs.Transport;

public sealed record CalendarExportFile(
    string FileName,
    byte[] Content);
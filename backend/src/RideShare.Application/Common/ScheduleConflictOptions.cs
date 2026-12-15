namespace RideShare.Application.Common;

public sealed class ScheduleConflictOptions
{
    public const string SectionName = "ScheduleConflict";
    public static readonly TimeSpan DefaultDepartureWindow = TimeSpan.FromHours(2);

    public TimeSpan DepartureWindow { get; set; } = DefaultDepartureWindow;

    public TimeSpan ResolveDepartureWindow() =>
        DepartureWindow >= TimeSpan.Zero
            ? DepartureWindow
            : DefaultDepartureWindow;
}
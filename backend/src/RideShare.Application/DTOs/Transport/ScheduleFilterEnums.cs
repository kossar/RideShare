namespace RideShare.Application.DTOs.Transport;

public enum ScheduleTimeframeFilter
{
    Upcoming = 0,
    Past = 1,
    All = 2
}

public enum ScheduleRoleFilter
{
    Passenger = 0,
    Driver = 1
}

public enum ScheduleStatusFilter
{
    Open = 0,
    Submitted = 1,
    Accepted = 2,
    Denied = 3,
    Completed = 4,
    Cancelled = 5,
    NoShow = 6,
    Expired = 7,
    CancelledOrDenied = 8
}
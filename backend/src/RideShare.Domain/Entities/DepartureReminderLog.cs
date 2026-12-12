using RideShare.Domain.Common;
using RideShare.Domain.Identity;

namespace RideShare.Domain.Entities;

public class DepartureReminderLog : DomainEntity
{
    public Guid TransportId { get; set; }
    public Transport? Transport { get; set; }

    public Guid UserId { get; set; }
    public User? User { get; set; }

    public int LeadMinutes { get; set; }
    public DateTime ScheduledDepartureAtUtc { get; set; }
    public DateTime SentAtUtc { get; set; }
}
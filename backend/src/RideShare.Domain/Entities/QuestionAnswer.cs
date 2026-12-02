using RideShare.Domain.Common;
using RideShare.Domain.Identity;

namespace RideShare.Domain.Entities;

public class QuestionAnswer : DomainEntity
{
    public Guid UserId { get; set; }
    public User? User { get; set; }
    public string Question { get; set; } = default!;
    public string Answer { get; set; } = default!;
}
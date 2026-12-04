namespace RideShare.Application.DTOs.Faq;

public class FaqItemModel
{
    public Guid Id { get; set; }
    public string Question { get; set; } = default!;
    public string Answer { get; set; } = default!;
    public DateTime CreatedAt { get; set; }
    public DateTime? ModifiedAt { get; set; }
}
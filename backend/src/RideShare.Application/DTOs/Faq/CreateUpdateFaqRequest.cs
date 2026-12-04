namespace RideShare.Application.DTOs.Faq;

public class CreateUpdateFaqRequest
{
    public string Question { get; set; } = default!;
    public string Answer { get; set; } = default!;
}
namespace RideShare.Domain.Entities;

public class IdempotencyRecord
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public string RequestMethod { get; set; } = default!;
    public string RequestPath { get; set; } = default!;
    public string IdempotencyKey { get; set; } = default!;
    public string RequestHash { get; set; } = default!;
    public bool IsCompleted { get; set; }
    public int? ResponseStatusCode { get; set; }
    public string? ResponseContentType { get; set; }
    public string? ResponseBody { get; set; }
    public string? LocationHeader { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime ExpiresAtUtc { get; set; }
}
namespace RideShare.Application.DTOs.Transport;

public enum TransportOutcome
{
    Success,
    NotFound,
    Forbidden,
    BadRequest,
    Conflict
}

public class TransportActionResult<T>
{
    public TransportOutcome Outcome { get; init; }
    public string? ErrorMessage { get; init; }
    public T? Data { get; init; }
}

public static class TransportActionResult
{
    public static TransportActionResult<T> Ok<T>(T data) => new() { Outcome = TransportOutcome.Success, Data = data };
    public static TransportActionResult<T> NotFound<T>(string message) => new() { Outcome = TransportOutcome.NotFound, ErrorMessage = message };
    public static TransportActionResult<T> Forbidden<T>(string message) => new() { Outcome = TransportOutcome.Forbidden, ErrorMessage = message };
    public static TransportActionResult<T> BadRequest<T>(string message) => new() { Outcome = TransportOutcome.BadRequest, ErrorMessage = message };
    public static TransportActionResult<T> Conflict<T>(string message) => new() { Outcome = TransportOutcome.Conflict, ErrorMessage = message };
}
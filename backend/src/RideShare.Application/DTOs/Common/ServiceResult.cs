namespace RideShare.Application.DTOs.Common;

public enum ServiceOutcome
{
    Success,
    NotFound,
    Forbidden,
    BadRequest,
    Conflict
}

public class ServiceResult<T>
{
    public ServiceOutcome Outcome { get; init; }
    public string? ErrorMessage { get; init; }
    public string? ErrorCode { get; init; }
    public T? Data { get; init; }
}

public static class ServiceResult
{
    public static ServiceResult<T> Ok<T>(T data) => new() { Outcome = ServiceOutcome.Success, Data = data };
    public static ServiceResult<T> NotFound<T>(string message, string? errorCode = null) =>
        new() { Outcome = ServiceOutcome.NotFound, ErrorMessage = message, ErrorCode = errorCode };
    public static ServiceResult<T> Forbidden<T>(string message, string? errorCode = null) =>
        new() { Outcome = ServiceOutcome.Forbidden, ErrorMessage = message, ErrorCode = errorCode };
    public static ServiceResult<T> BadRequest<T>(string message, string? errorCode = null) =>
        new() { Outcome = ServiceOutcome.BadRequest, ErrorMessage = message, ErrorCode = errorCode };
    public static ServiceResult<T> Conflict<T>(string message, string? errorCode = null) =>
        new() { Outcome = ServiceOutcome.Conflict, ErrorMessage = message, ErrorCode = errorCode };
}
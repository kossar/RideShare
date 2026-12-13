using System.Diagnostics.CodeAnalysis;

namespace RideShare.Application.DTOs.Common;

public enum ServiceOutcome
{
    Success,
    NotFound,
    Forbidden,
    BadRequest,
    Conflict,
    Unauthorized,
    LockedOut
}

/// <summary>
/// Represents the outcome of a void Application service operation with invalid states unrepresentable.
/// </summary>
public sealed class ServiceResult
{
    private static readonly ServiceResult SuccessInstance = new(
        ServiceOutcome.Success,
        Array.Empty<string>(),
        errorMessage: null,
        errorCode: null);

    private ServiceResult(
        ServiceOutcome outcome,
        IReadOnlyList<string> errors,
        string? errorMessage,
        string? errorCode)
    {
        Outcome = outcome;
        Errors = errors;
        ErrorMessage = errorMessage;
        ErrorCode = errorCode;
    }

    public ServiceOutcome Outcome { get; }
    public string? ErrorMessage { get; }
    public string? ErrorCode { get; }
    public IReadOnlyList<string> Errors { get; }

    [MemberNotNullWhen(false, nameof(ErrorMessage))]
    public bool IsSuccess => Outcome == ServiceOutcome.Success;

    public TResult Match<TResult>(
        Func<TResult> onSuccess,
        Func<ServiceResult, TResult> onFailure)
    {
        ArgumentNullException.ThrowIfNull(onSuccess);
        ArgumentNullException.ThrowIfNull(onFailure);
        return IsSuccess ? onSuccess() : onFailure(this);
    }

    public ServiceResult<TTarget> ToFailure<TTarget>() where TTarget : notnull
    {
        if (IsSuccess)
        {
            throw new InvalidOperationException("Cannot convert a successful ServiceResult to a failure result.");
        }

        return ServiceResult<TTarget>.CreateFailure(Outcome, Errors, ErrorCode);
    }

    public static ServiceResult Ok() => SuccessInstance;

    public static ServiceResult NotFound(string message, ApiErrorCode? errorCode = null) =>
        Failure(ServiceOutcome.NotFound, message, errorCode);

    public static ServiceResult Forbidden(string message, ApiErrorCode? errorCode = null) =>
        Failure(ServiceOutcome.Forbidden, message, errorCode);

    public static ServiceResult BadRequest(string message, ApiErrorCode? errorCode = null) =>
        Failure(ServiceOutcome.BadRequest, message, errorCode);

    public static ServiceResult BadRequest(IEnumerable<string> messages, ApiErrorCode? errorCode = null) =>
        Failure(ServiceOutcome.BadRequest, messages, errorCode);

    public static ServiceResult Conflict(string message, ApiErrorCode? errorCode = null) =>
        Failure(ServiceOutcome.Conflict, message, errorCode);

    public static ServiceResult Unauthorized(string message, ApiErrorCode? errorCode = null) =>
        Failure(ServiceOutcome.Unauthorized, message, errorCode);

    public static ServiceResult LockedOut(string message, ApiErrorCode? errorCode = null) =>
        Failure(ServiceOutcome.LockedOut, message, errorCode);

    public static ServiceResult<T> Ok<T>(T data) where T : notnull =>
        ServiceResult<T>.CreateSuccess(data);

    public static ServiceResult<T> NotFound<T>(string message, ApiErrorCode? errorCode = null) where T : notnull =>
        ServiceResult<T>.CreateFailure(ServiceOutcome.NotFound, message, errorCode);

    public static ServiceResult<T> Forbidden<T>(string message, ApiErrorCode? errorCode = null) where T : notnull =>
        ServiceResult<T>.CreateFailure(ServiceOutcome.Forbidden, message, errorCode);

    public static ServiceResult<T> BadRequest<T>(string message, ApiErrorCode? errorCode = null) where T : notnull =>
        ServiceResult<T>.CreateFailure(ServiceOutcome.BadRequest, message, errorCode);

    public static ServiceResult<T> BadRequest<T>(IEnumerable<string> messages, ApiErrorCode? errorCode = null) where T : notnull =>
        ServiceResult<T>.CreateFailure(ServiceOutcome.BadRequest, messages, errorCode);

    public static ServiceResult<T> Conflict<T>(string message, ApiErrorCode? errorCode = null) where T : notnull =>
        ServiceResult<T>.CreateFailure(ServiceOutcome.Conflict, message, errorCode);

    public static ServiceResult<T> Unauthorized<T>(string message, ApiErrorCode? errorCode = null) where T : notnull =>
        ServiceResult<T>.CreateFailure(ServiceOutcome.Unauthorized, message, errorCode);

    public static ServiceResult<T> LockedOut<T>(string message, ApiErrorCode? errorCode = null) where T : notnull =>
        ServiceResult<T>.CreateFailure(ServiceOutcome.LockedOut, message, errorCode);

    private static ServiceResult Failure(ServiceOutcome outcome, string message, ApiErrorCode? errorCode)
    {
        var (errors, errorMessage) = NormalizeFailureMessages(message);
        return new ServiceResult(outcome, errors, errorMessage, errorCode?.Value);
    }

    private static ServiceResult Failure(ServiceOutcome outcome, IEnumerable<string> messages, ApiErrorCode? errorCode)
    {
        var (errors, errorMessage) = NormalizeFailureMessages(messages);
        return new ServiceResult(outcome, errors, errorMessage, errorCode?.Value);
    }

    internal static ServiceResult CreateFailure(ServiceOutcome outcome, IEnumerable<string> messages, string? errorCode)
    {
        if (outcome == ServiceOutcome.Success)
        {
            throw new ArgumentException("Failure result cannot use Success outcome.", nameof(outcome));
        }

        var (errors, errorMessage) = NormalizeFailureMessages(messages);
        return new ServiceResult(outcome, errors, errorMessage, errorCode);
    }

    internal static (IReadOnlyList<string> Errors, string ErrorMessage) NormalizeFailureMessages(string message)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            throw new ArgumentException("Error message cannot be null or whitespace.", nameof(message));
        }

        var trimmed = message.Trim();
        return (Array.AsReadOnly([trimmed]), trimmed);
    }

    internal static (IReadOnlyList<string> Errors, string ErrorMessage) NormalizeFailureMessages(IEnumerable<string> messages)
    {
        ArgumentNullException.ThrowIfNull(messages);

        var normalized = messages
            .Where(m => !string.IsNullOrWhiteSpace(m))
            .Select(m => m.Trim())
            .ToArray();

        if (normalized.Length == 0)
        {
            throw new ArgumentException("At least one non-empty error message is required.", nameof(messages));
        }

        return (Array.AsReadOnly(normalized), string.Join(" ", normalized));
    }
}

/// <summary>
/// Represents the outcome of an Application service operation returning <typeparamref name="T"/>,
/// with invalid states unrepresentable.
/// </summary>
public sealed class ServiceResult<T> where T : notnull
{
    private ServiceResult(
        ServiceOutcome outcome,
        T? data,
        IReadOnlyList<string> errors,
        string? errorMessage,
        string? errorCode)
    {
        Outcome = outcome;
        Data = data;
        Errors = errors;
        ErrorMessage = errorMessage;
        ErrorCode = errorCode;
    }

    public ServiceOutcome Outcome { get; }
    public string? ErrorMessage { get; }
    public string? ErrorCode { get; }
    public IReadOnlyList<string> Errors { get; }
    public T? Data { get; }

    [MemberNotNullWhen(true, nameof(Data))]
    [MemberNotNullWhen(false, nameof(ErrorMessage))]
    public bool IsSuccess => Outcome == ServiceOutcome.Success;

    public TResult Match<TResult>(
        Func<T, TResult> onSuccess,
        Func<ServiceResult<T>, TResult> onFailure)
    {
        ArgumentNullException.ThrowIfNull(onSuccess);
        ArgumentNullException.ThrowIfNull(onFailure);
        return IsSuccess ? onSuccess(Data) : onFailure(this);
    }

    public ServiceResult ToFailure()
    {
        if (IsSuccess)
        {
            throw new InvalidOperationException("Cannot convert a successful ServiceResult to a failure result.");
        }

        return ServiceResult.CreateFailure(Outcome, Errors, ErrorCode);
    }

    public ServiceResult<TTarget> ToFailure<TTarget>() where TTarget : notnull
    {
        if (IsSuccess)
        {
            throw new InvalidOperationException("Cannot convert a successful ServiceResult to a failure result.");
        }

        return ServiceResult<TTarget>.CreateFailure(Outcome, Errors, ErrorCode);
    }

    internal static ServiceResult<T> CreateSuccess(T data)
    {
        ArgumentNullException.ThrowIfNull(data);
        return new ServiceResult<T>(
            ServiceOutcome.Success,
            data,
            Array.Empty<string>(),
            errorMessage: null,
            errorCode: null);
    }

    internal static ServiceResult<T> CreateFailure(ServiceOutcome outcome, string message, ApiErrorCode? errorCode)
    {
        if (outcome == ServiceOutcome.Success)
        {
            throw new ArgumentException("Failure result cannot use Success outcome.", nameof(outcome));
        }

        var (errors, errorMessage) = ServiceResult.NormalizeFailureMessages(message);
        return new ServiceResult<T>(outcome, default, errors, errorMessage, errorCode?.Value);
    }

    internal static ServiceResult<T> CreateFailure(ServiceOutcome outcome, IEnumerable<string> messages, ApiErrorCode? errorCode) =>
        CreateFailure(outcome, messages, errorCode?.Value);

    internal static ServiceResult<T> CreateFailure(ServiceOutcome outcome, IEnumerable<string> messages, string? errorCode)
    {
        if (outcome == ServiceOutcome.Success)
        {
            throw new ArgumentException("Failure result cannot use Success outcome.", nameof(outcome));
        }

        var (errors, errorMessage) = ServiceResult.NormalizeFailureMessages(messages);
        return new ServiceResult<T>(outcome, default, errors, errorMessage, errorCode);
    }
}
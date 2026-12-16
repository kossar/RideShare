namespace RideShare.Application.DTOs.Common;

public static class ApiErrorCodes
{
    public const string ValidationFailed = "validation_failed";
    public const string BadRequest = "bad_request";
    public const string RouteBodyIdMismatch = "route_body_id_mismatch";
    public const string InvalidIdempotencyKey = "invalid_idempotency_key";
    public const string IdempotencyKeyPayloadMismatch = "idempotency_key_payload_mismatch";
    public const string IdempotencyKeyInProgress = "idempotency_key_in_progress";
    public const string Unauthorized = "unauthorized";
    public const string InvalidCredentials = "invalid_credentials";
    public const string InvalidRefreshToken = "invalid_refresh_token";
    public const string AccountLocked = "account_locked";
    public const string Forbidden = "forbidden";
    public const string NotFound = "not_found";
    public const string MethodNotAllowed = "method_not_allowed";
    public const string Conflict = "conflict";
    public const string ScheduleConflict = "schedule_conflict";
    public const string AlreadyAccepted = "already_accepted";
    public const string AlreadyDeclined = "already_declined";
    public const string AlreadyCancelled = "already_cancelled";
    public const string AlreadyCompleted = "already_completed";
    public const string AlreadyNoShow = "already_no_show";
    public const string PayloadTooLarge = "payload_too_large";
    public const string UnsupportedMediaType = "unsupported_media_type";
    public const string RateLimitExceeded = "rate_limit_exceeded";
    public const string NoShowCooldown = "no_show_cooldown";
    public const string EmailVerificationRequired = "email_verification_required";
    public const string InternalError = "internal_error";
}

/// <summary>
/// Typed machine-readable error code value object preventing ad-hoc raw string error codes.
/// </summary>
public sealed record ApiErrorCode
{
    private ApiErrorCode(string value) => Value = value;

    public string Value { get; }

    public static readonly ApiErrorCode ValidationFailed = new(ApiErrorCodes.ValidationFailed);
    public static readonly ApiErrorCode BadRequest = new(ApiErrorCodes.BadRequest);
    public static readonly ApiErrorCode RouteBodyIdMismatch = new(ApiErrorCodes.RouteBodyIdMismatch);
    public static readonly ApiErrorCode InvalidIdempotencyKey = new(ApiErrorCodes.InvalidIdempotencyKey);
    public static readonly ApiErrorCode IdempotencyKeyPayloadMismatch = new(ApiErrorCodes.IdempotencyKeyPayloadMismatch);
    public static readonly ApiErrorCode IdempotencyKeyInProgress = new(ApiErrorCodes.IdempotencyKeyInProgress);
    public static readonly ApiErrorCode Unauthorized = new(ApiErrorCodes.Unauthorized);
    public static readonly ApiErrorCode InvalidCredentials = new(ApiErrorCodes.InvalidCredentials);
    public static readonly ApiErrorCode InvalidRefreshToken = new(ApiErrorCodes.InvalidRefreshToken);
    public static readonly ApiErrorCode AccountLocked = new(ApiErrorCodes.AccountLocked);
    public static readonly ApiErrorCode Forbidden = new(ApiErrorCodes.Forbidden);
    public static readonly ApiErrorCode NotFound = new(ApiErrorCodes.NotFound);
    public static readonly ApiErrorCode MethodNotAllowed = new(ApiErrorCodes.MethodNotAllowed);
    public static readonly ApiErrorCode Conflict = new(ApiErrorCodes.Conflict);
    public static readonly ApiErrorCode ScheduleConflict = new(ApiErrorCodes.ScheduleConflict);
    public static readonly ApiErrorCode AlreadyAccepted = new(ApiErrorCodes.AlreadyAccepted);
    public static readonly ApiErrorCode AlreadyDeclined = new(ApiErrorCodes.AlreadyDeclined);
    public static readonly ApiErrorCode AlreadyCancelled = new(ApiErrorCodes.AlreadyCancelled);
    public static readonly ApiErrorCode AlreadyCompleted = new(ApiErrorCodes.AlreadyCompleted);
    public static readonly ApiErrorCode AlreadyNoShow = new(ApiErrorCodes.AlreadyNoShow);
    public static readonly ApiErrorCode PayloadTooLarge = new(ApiErrorCodes.PayloadTooLarge);
    public static readonly ApiErrorCode UnsupportedMediaType = new(ApiErrorCodes.UnsupportedMediaType);
    public static readonly ApiErrorCode RateLimitExceeded = new(ApiErrorCodes.RateLimitExceeded);
    public static readonly ApiErrorCode NoShowCooldown = new(ApiErrorCodes.NoShowCooldown);
    public static readonly ApiErrorCode EmailVerificationRequired = new(ApiErrorCodes.EmailVerificationRequired);
    public static readonly ApiErrorCode InternalError = new(ApiErrorCodes.InternalError);

    public override string ToString() => Value;
}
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
    public const string UnsupportedMediaType = "unsupported_media_type";
    public const string RateLimitExceeded = "rate_limit_exceeded";
    public const string NoShowCooldown = "no_show_cooldown";
    public const string EmailVerificationRequired = "email_verification_required";
    public const string InternalError = "internal_error";
}
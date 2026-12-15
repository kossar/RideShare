using System.Security.Cryptography;
using System.Text;
using RideShare.Application.Common;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Transport;
using RideShare.Application.Interfaces;
using RideShare.Domain.Entities;
using RideShare.Domain.Enums;

namespace RideShare.Application.Services;

public class TripShareService : ITripShareService
{
    public static readonly TimeSpan PostTerminalGracePeriod = TimeSpan.FromHours(2);
    public static readonly TimeSpan AcceptedPostDepartureBuffer = TimeSpan.FromHours(24);
    private const int TokenByteLength = 24;

    private readonly IUnitOfWork _unitOfWork;
    private readonly IFrontendUrlProvider _frontendUrlProvider;
    private readonly TimeProvider _timeProvider;

    public TripShareService(
        IUnitOfWork unitOfWork,
        IFrontendUrlProvider? frontendUrlProvider = null,
        TimeProvider? timeProvider = null)
    {
        _unitOfWork = unitOfWork;
        _frontendUrlProvider = frontendUrlProvider ?? DefaultFrontendUrlProvider.Instance;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public async Task<ServiceResult<CalendarExportFile>> GetCalendarExportAsync(
        Guid transportId,
        Guid actingUserId,
        CancellationToken cancellationToken = default)
    {
        var info = await _unitOfWork.Transports.GetCalendarExportInfoAsync(transportId, cancellationToken);
        if (info == null)
        {
            return ServiceResult.NotFound<CalendarExportFile>("Transport match not found.");
        }

        if (info.NeedUserId != actingUserId && info.OfferUserId != actingUserId)
        {
            return ServiceResult.Forbidden<CalendarExportFile>("You are not a participant of this ride match.");
        }

        if (info.Status != ETransportStatus.Accepted)
        {
            return ServiceResult.Forbidden<CalendarExportFile>("Calendar export is only available for accepted rides.");
        }

        var isPassenger = info.NeedUserId == actingUserId;
        var counterpartName = isPassenger ? info.DriverFullName : info.PassengerFullName;
        var role = isPassenger ? "Passenger" : "Driver";
        var estimatedMinutes = IcsCalendarBuilder.EstimateDurationMinutes(
            info.OriginLatitude,
            info.OriginLongitude,
            info.DestinationLatitude,
            info.DestinationLongitude,
            info.StopWaypoints);

        var adSegment = info.IsNeedAd ? "transportneeds" : "transportoffers";
        var deepLinkUrl = _frontendUrlProvider.BuildUrl($"/{adSegment}/{info.TargetAdId}");

        var bytes = IcsCalendarBuilder.BuildRideCalendarBytes(new CalendarRideDetails(
            info.TransportId,
            info.OriginCity,
            info.OriginAddress,
            info.DestinationCity,
            info.DestinationAddress,
            info.StartAtUtc,
            estimatedMinutes,
            role,
            counterpartName,
            info.VehicleSummary,
            deepLinkUrl,
            _timeProvider.GetUtcNow().UtcDateTime));

        var fileName = BuildCalendarFileName(info.OriginCity, info.DestinationCity);
        return ServiceResult.Ok(new CalendarExportFile(fileName, bytes));
    }

    public async Task<ServiceResult<TripShareLinkModel>> CreateOrGetShareLinkAsync(
        Guid transportId,
        Guid actingUserId,
        CancellationToken cancellationToken = default)
    {
        var preCheck = await _unitOfWork.Transports.GetShareAccessInfoAsync(transportId, cancellationToken);
        var preValidation = ValidateShareCreationAccess(preCheck, actingUserId);
        if (preValidation != null)
        {
            return preValidation;
        }

        var normalizedBaseUrl = _frontendUrlProvider.BaseUrl;

        try
        {
            return await _unitOfWork.ExecuteInTransactionAsync(async ct =>
            {
                await _unitOfWork.Transports.LockForShareLinkAsync(transportId, ct);

                var access = await _unitOfWork.Transports.GetShareAccessInfoAsync(transportId, ct);
                var validation = ValidateShareCreationAccess(access, actingUserId);
                if (validation != null)
                {
                    return validation;
                }

                var utcNow = _timeProvider.GetUtcNow().UtcDateTime;
                var existing = await _unitOfWork.TripShares.GetActiveByTransportAndUserAsync(
                    transportId,
                    actingUserId,
                    utcNow,
                    ct);
                if (existing != null)
                {
                    return ServiceResult.Ok(ToModel(existing, normalizedBaseUrl));
                }

                await _unitOfWork.TripShares.RevokeExpiredForTransportAndUserAsync(
                    transportId,
                    actingUserId,
                    utcNow,
                    ct);

                var startAtUtc = DateTime.SpecifyKind(access!.StartAtUtc, DateTimeKind.Utc);
                var candidateExpiry = startAtUtc.Add(AcceptedPostDepartureBuffer);
                var minExpiry = utcNow.Add(AcceptedPostDepartureBuffer);
                var expiresAtUtc = candidateExpiry > minExpiry ? candidateExpiry : minExpiry;

                var share = new TripShare
                {
                    Id = Guid.NewGuid(),
                    TransportId = transportId,
                    CreatedByUserId = actingUserId,
                    Token = GenerateToken(),
                    ExpiresAtUtc = expiresAtUtc
                };

                _unitOfWork.TripShares.Add(share);
                await _unitOfWork.SaveChangesAsync(ct);

                return ServiceResult.Ok(ToModel(share, normalizedBaseUrl));
            }, cancellationToken);
        }
        catch (UniqueConstraintViolationException)
        {
            _unitOfWork.ClearChangeTracker();

            var utcNow = _timeProvider.GetUtcNow().UtcDateTime;
            var committed = await _unitOfWork.TripShares.GetActiveByTransportAndUserAsync(
                transportId,
                actingUserId,
                utcNow,
                cancellationToken);
            if (committed != null)
            {
                return ServiceResult.Ok(ToModel(committed, normalizedBaseUrl));
            }

            throw;
        }
    }

    private static ServiceResult<TripShareLinkModel>? ValidateShareCreationAccess(
        TransportShareAccessInfo? access,
        Guid actingUserId)
    {
        if (access == null)
        {
            return ServiceResult.NotFound<TripShareLinkModel>("Transport match not found.");
        }

        if (access.NeedUserId != actingUserId && access.OfferUserId != actingUserId)
        {
            return ServiceResult.Forbidden<TripShareLinkModel>("You are not a participant of this ride match.");
        }

        if (access.Status != ETransportStatus.Accepted)
        {
            return ServiceResult.Conflict<TripShareLinkModel>("Trip safety links can only be created for accepted rides.");
        }

        return null;
    }

    public async Task<ServiceResult> RevokeShareLinkAsync(
        Guid transportId,
        Guid actingUserId,
        CancellationToken cancellationToken = default)
    {
        var access = await _unitOfWork.Transports.GetShareAccessInfoAsync(transportId, cancellationToken);
        if (access == null)
        {
            return ServiceResult.NotFound("Transport match not found.");
        }

        if (access.NeedUserId != actingUserId && access.OfferUserId != actingUserId)
        {
            return ServiceResult.Forbidden("You are not a participant of this ride match.");
        }

        var utcNow = _timeProvider.GetUtcNow().UtcDateTime;
        var updated = await _unitOfWork.TripShares.RevokeActiveForTransportAndUserAsync(
            transportId,
            actingUserId,
            utcNow,
            cancellationToken);
        if (updated > 0)
        {
            await _unitOfWork.SaveChangesAsync(cancellationToken);
        }

        return ServiceResult.Ok();
    }

    public async Task<ServiceResult<PublicTripShareModel>> GetPublicTripShareAsync(
        string token,
        CancellationToken cancellationToken = default)
    {
        var trimmed = token?.Trim();
        if (string.IsNullOrEmpty(trimmed) || trimmed.Length > 64)
        {
            return ServiceResult.NotFound<PublicTripShareModel>("Trip safety link not found or expired.");
        }

        var utcNow = _timeProvider.GetUtcNow().UtcDateTime;
        var model = await _unitOfWork.TripShares.GetPublicByTokenAsync(trimmed, utcNow, cancellationToken);
        if (model == null)
        {
            return ServiceResult.NotFound<PublicTripShareModel>("Trip safety link not found or expired.");
        }

        return ServiceResult.Ok(model);
    }

    private static string GenerateToken()
    {
        var bytes = RandomNumberGenerator.GetBytes(TokenByteLength);
        return Convert.ToBase64String(bytes)
            .Replace('+', '-')
            .Replace('/', '_')
            .TrimEnd('=');
    }

    private sealed class DefaultFrontendUrlProvider : IFrontendUrlProvider
    {
        public static readonly DefaultFrontendUrlProvider Instance = new();
        public string BaseUrl => FrontendOptions.DefaultBaseUrl;

        public string BuildUrl(string relativePath, params (string Key, string Value)[] queryParameters)
        {
            var normalizedPath = relativePath.StartsWith('/') ? relativePath : $"/{relativePath}";
            if (queryParameters.Length == 0)
            {
                return $"{BaseUrl}{normalizedPath}";
            }

            var query = string.Join(
                "&",
                queryParameters.Select(p => $"{Uri.EscapeDataString(p.Key)}={Uri.EscapeDataString(p.Value)}"));
            return $"{BaseUrl}{normalizedPath}?{query}";
        }
    }

    private static TripShareLinkModel ToModel(TripShare share, string baseUrl)
    {
        var sharePath = $"/trip/{share.Token}";
        return new TripShareLinkModel
        {
            Token = share.Token,
            SharePath = sharePath,
            ShareUrl = $"{baseUrl}{sharePath}",
            ExpiresAtUtc = share.ExpiresAtUtc,
            CreatedAtUtc = share.CreatedAt
        };
    }

    private static string BuildCalendarFileName(string originCity, string destinationCity)
    {
        var originSlug = SanitizeFileSlug(originCity);
        var destSlug = SanitizeFileSlug(destinationCity);
        if (string.IsNullOrEmpty(originSlug) || string.IsNullOrEmpty(destSlug))
        {
            return "rideshare-trip.ics";
        }

        return $"rideshare-{originSlug}-{destSlug}.ics";
    }

    private static string SanitizeFileSlug(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        var sb = new StringBuilder(value.Length);
        foreach (var ch in value.Trim().ToLowerInvariant())
        {
            if (char.IsAsciiLetterOrDigit(ch))
            {
                sb.Append(ch);
            }
            else if (ch is ' ' or '-' or '_' && sb.Length > 0 && sb[^1] != '-')
            {
                sb.Append('-');
            }
        }

        return sb.ToString().Trim('-');
    }
}
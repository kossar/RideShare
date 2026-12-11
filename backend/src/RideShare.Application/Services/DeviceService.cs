using Microsoft.Extensions.Logging;
using RideShare.Application.Common;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Device;
using RideShare.Application.Interfaces;
using RideShare.Domain.Entities;
using RideShare.Domain.Enums;

namespace RideShare.Application.Services;

public class DeviceService : IDeviceService
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly ILogger<DeviceService> _logger;

    public DeviceService(IUnitOfWork unitOfWork, ILogger<DeviceService> logger)
    {
        _unitOfWork = unitOfWork;
        _logger = logger;
    }

    public Task<PagedResult<UserDeviceModel>> GetForUserAsync(
        Guid actingUserId,
        int page = PaginationParams.DefaultPage,
        int pageSize = PaginationParams.DefaultPageSize,
        CancellationToken cancellationToken = default)
    {
        return _unitOfWork.UserDevices.GetPagedForUserAsync(actingUserId, page, pageSize, cancellationToken);
    }

    public async Task<UserDeviceModel> RegisterAsync(
        Guid actingUserId,
        RegisterDeviceRequest request,
        Guid? sessionFamilyId = null,
        CancellationToken cancellationToken = default)
    {
        var platform = Enum.Parse<EDevicePlatform>(request.Platform.Trim(), ignoreCase: true);
        var normalizedToken = request.PushToken.Trim();
        var normalizedDeviceName = string.IsNullOrWhiteSpace(request.DeviceName)
            ? null
            : Truncate(request.DeviceName.Trim(), 256);
        var normalizedLocale = SupportedLocales.NormalizeOrNull(request.Locale);
        var now = DateTime.UtcNow;

        var existing = await _unitOfWork.UserDevices.GetActiveByPushTokenAsync(normalizedToken, cancellationToken);
        if (existing != null)
        {
            ApplyDeviceRegistration(existing, actingUserId, sessionFamilyId, platform, normalizedDeviceName, normalizedLocale, request.Locale != null, now);
            await _unitOfWork.SaveChangesAsync(cancellationToken);
            return ToModel(existing);
        }

        var device = new UserDevice
        {
            Id = Guid.NewGuid(),
            UserId = actingUserId,
            SessionFamilyId = sessionFamilyId,
            Platform = platform,
            PushToken = normalizedToken,
            DeviceName = normalizedDeviceName,
            Locale = normalizedLocale,
            LastSeenAt = now
        };

        _unitOfWork.UserDevices.Add(device);

        try
        {
            await _unitOfWork.SaveChangesAsync(cancellationToken);
            return ToModel(device);
        }
        catch (UniqueConstraintViolationException)
        {
            _unitOfWork.UserDevices.Detach(device);
            var concurrent = await _unitOfWork.UserDevices.GetActiveByPushTokenAsync(normalizedToken, cancellationToken);
            if (concurrent == null)
            {
                throw;
            }

            ApplyDeviceRegistration(concurrent, actingUserId, sessionFamilyId, platform, normalizedDeviceName, normalizedLocale, request.Locale != null, now);
            await _unitOfWork.SaveChangesAsync(cancellationToken);
            return ToModel(concurrent);
        }
    }

    public async Task<ServiceResult<bool>> UnregisterByIdAsync(
        Guid deviceId,
        Guid actingUserId,
        CancellationToken cancellationToken = default)
    {
        var device = await _unitOfWork.UserDevices.GetByIdAsync(deviceId, cancellationToken);
        if (device == null)
        {
            return ServiceResult.NotFound<bool>("Device not found.");
        }

        if (device.UserId != actingUserId)
        {
            return ServiceResult.Forbidden<bool>("You are not authorized to unregister this device.");
        }

        SoftDeleteDevice(device);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        _logger.LogInformation("Unregistered push device {DeviceId} for user {UserId}.", deviceId, actingUserId);
        return ServiceResult.Ok(true);
    }

    public async Task<ServiceResult<bool>> UnregisterByTokenAsync(
        string pushToken,
        Guid actingUserId,
        CancellationToken cancellationToken = default)
    {
        var normalizedToken = pushToken.Trim();
        var device = await _unitOfWork.UserDevices.GetActiveByUserAndPushTokenAsync(
            actingUserId,
            normalizedToken,
            cancellationToken);

        if (device == null)
        {
            return ServiceResult.NotFound<bool>("Device not found.");
        }

        SoftDeleteDevice(device);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        _logger.LogInformation("Unregistered push device {DeviceId} by token for user {UserId}.", device.Id, actingUserId);
        return ServiceResult.Ok(true);
    }

    private static void ApplyDeviceRegistration(
        UserDevice device,
        Guid actingUserId,
        Guid? sessionFamilyId,
        EDevicePlatform platform,
        string? normalizedDeviceName,
        string? normalizedLocale,
        bool hasExplicitLocale,
        DateTime nowUtc)
    {
        var sameUser = device.UserId == actingUserId;
        device.UserId = actingUserId;
        device.SessionFamilyId = sameUser ? (sessionFamilyId ?? device.SessionFamilyId) : sessionFamilyId;
        device.Platform = platform;
        device.DeviceName = sameUser ? (normalizedDeviceName ?? device.DeviceName) : normalizedDeviceName;
        device.Locale = sameUser
            ? (hasExplicitLocale ? normalizedLocale : device.Locale)
            : normalizedLocale;
        device.LastSeenAt = nowUtc;
    }

    private static void SoftDeleteDevice(UserDevice device)
    {
        device.IsDeleted = true;
        device.DeletedAt = DateTime.UtcNow;
    }

    private static UserDeviceModel ToModel(UserDevice device) => new()
    {
        Id = device.Id,
        Platform = device.Platform.ToString(),
        DeviceName = device.DeviceName,
        Locale = device.Locale,
        LastSeenAt = device.LastSeenAt,
        CreatedAt = device.CreatedAt
    };

    private static string Truncate(string value, int maxLength) =>
        value.Length <= maxLength ? value : value[..maxLength];
}
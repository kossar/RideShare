using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Identity;
using RideShare.Application.Interfaces;

namespace RideShare.Application.Services;

public sealed class AccountPrivacyService : IAccountPrivacyService
{
    private readonly IIdentityAccountGateway _identityGateway;
    private readonly IAccountDataExportRepository _accountDataExportRepository;
    private readonly IUnitOfWork _unitOfWork;
    private readonly ISessionRevocationService _sessionRevocationService;
    private readonly IMatchLifecycleService? _matchLifecycleService;
    private readonly IFileStorageService? _fileStorageService;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<AccountPrivacyService> _logger;

    public AccountPrivacyService(
        IIdentityAccountGateway identityGateway,
        IAccountDataExportRepository accountDataExportRepository,
        IUnitOfWork unitOfWork,
        ISessionRevocationService sessionRevocationService,
        TimeProvider? timeProvider = null,
        ILogger<AccountPrivacyService>? logger = null,
        IMatchLifecycleService? matchLifecycleService = null,
        IFileStorageService? fileStorageService = null)
    {
        _identityGateway = identityGateway;
        _accountDataExportRepository = accountDataExportRepository;
        _unitOfWork = unitOfWork;
        _sessionRevocationService = sessionRevocationService;
        _matchLifecycleService = matchLifecycleService;
        _fileStorageService = fileStorageService;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _logger = logger ?? NullLogger<AccountPrivacyService>.Instance;
    }

    public async Task<ServiceResult<AccountDataExportModel>> ExportDataAsync(
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        var export = await _accountDataExportRepository.GetUserDataExportAsync(userId, cancellationToken);
        if (export == null)
        {
            return ServiceResult.NotFound<AccountDataExportModel>("User profile not found.");
        }

        _logger.LogInformation("User {UserId} exported their account data", userId);
        return ServiceResult.Ok(export);
    }

    public async Task<ServiceResult> DeleteProfileAsync(
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        var txResult = await _unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            var appUser = await _identityGateway.FindByIdAsync(userId, ct);
            if (appUser == null || appUser.IsDeleted)
            {
                return ServiceResult.NotFound<DeleteProfileTxOutcome>("User profile not found.");
            }

            var previousAvatarUrl = appUser.AvatarUrl;
            var anonymizedEmail = $"deleted-{appUser.Id:N}@deleted.invalid";
            var now = _timeProvider.GetUtcNow().UtcDateTime;

            var cascade = _matchLifecycleService != null
                ? await _matchLifecycleService.CancelActiveMatchesAndFutureAdsForUserAsync(
                    appUser.Id,
                    now,
                    "Participant account was deleted.",
                    "the other participant deleted their account.",
                    ct)
                : MatchCascadeResult.Empty;

            await _unitOfWork.Users.LockUsersForUpdateAsync([appUser.Id], ct);
            if (!await _unitOfWork.Users.IsActiveAsync(appUser.Id, ct))
            {
                return ServiceResult.Unauthorized<DeleteProfileTxOutcome>("Your account is not active.");
            }

            var deleteIdentityResult = await _identityGateway.SoftDeleteAndAnonymizeAsync(
                appUser.Id,
                anonymizedEmail,
                now,
                ct);
            if (!deleteIdentityResult.IsSuccess)
            {
                return deleteIdentityResult.ToFailure<DeleteProfileTxOutcome>();
            }

            await _unitOfWork.SavedAlerts.SoftDeleteByUserIdAsync(appUser.Id, now, ct);
            await _unitOfWork.OfferWaitlists.SoftDeleteByUserIdAsync(appUser.Id, now, ct);
            await _unitOfWork.UserBlocks.SoftDeleteByUserIdAsync(appUser.Id, now, ct);
            await _unitOfWork.NotificationPreferences.SoftDeleteByUserIdAsync(appUser.Id, now, ct);
            await _unitOfWork.TripShares.RevokeAllForUserAsync(appUser.Id, now, ct);
            await _unitOfWork.TransportOffers.ClearLiveLocationForUserAsync(appUser.Id, now, ct);
            await _sessionRevocationService.RevokeAllUserSessionsPersistenceAsync(appUser.Id, now, ct);
            await _unitOfWork.SaveChangesAsync(ct);

            return ServiceResult.Ok(new DeleteProfileTxOutcome(cascade, previousAvatarUrl));
        }, cancellationToken);

        if (!txResult.IsSuccess)
        {
            return txResult.ToFailure();
        }

        await _sessionRevocationService.DisconnectUserSafelyAsync(userId, CancellationToken.None);

        if (_fileStorageService != null && !string.IsNullOrWhiteSpace(txResult.Data.PreviousAvatarUrl))
        {
            try
            {
                await _fileStorageService.DeleteAsync(txResult.Data.PreviousAvatarUrl, CancellationToken.None);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _logger.LogWarning(ex, "Best-effort deletion of avatar file during account deletion for user {UserId}", userId);
            }
        }

        if (_matchLifecycleService != null)
        {
            await _matchLifecycleService.DispatchCancellationNotificationsAsync(txResult.Data.Cascade, CancellationToken.None);
        }

        _logger.LogInformation("User {UserId} soft-deleted and anonymized their account", userId);
        return ServiceResult.Ok();
    }

    private sealed record DeleteProfileTxOutcome(MatchCascadeResult Cascade, string? PreviousAvatarUrl);
}
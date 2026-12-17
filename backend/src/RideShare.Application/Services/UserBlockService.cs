using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using RideShare.Application.Common;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Identity;
using RideShare.Application.DTOs.Transport;
using RideShare.Application.Helpers;
using RideShare.Application.Interfaces;
using RideShare.Domain.Entities;
using RideShare.Domain.Enums;

namespace RideShare.Application.Services;

public class UserBlockService : IUserBlockService
{
    private const string BlockCancellationReason = "Cancelled because a participant blocked the other user.";

    private readonly IUnitOfWork _unitOfWork;
    private readonly IPostCommitDispatcher _postCommitDispatcher;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<UserBlockService> _logger;

    public UserBlockService(
        IUnitOfWork unitOfWork,
        IRealtimeNotifier? realtimeNotifier = null,
        TimeProvider? timeProvider = null,
        ILogger<UserBlockService>? logger = null,
        IPostCommitDispatcher? postCommitDispatcher = null)
    {
        _unitOfWork = unitOfWork;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _logger = logger ?? NullLogger<UserBlockService>.Instance;
        _postCommitDispatcher = postCommitDispatcher
            ?? new PostCommitDispatcher(unitOfWork, realtimeNotifier: realtimeNotifier);
    }

    public Task<PagedResult<BlockedUserModel>> GetBlocksAsync(
        Guid blockerId,
        int page = PaginationParams.DefaultPage,
        int pageSize = PaginationParams.DefaultPageSize,
        CancellationToken cancellationToken = default)
    {
        var (normalizedPage, normalizedPageSize) = PaginationParams.Normalize(page, pageSize);
        return _unitOfWork.UserBlocks.GetPagedByBlockerAsync(
            blockerId,
            normalizedPage,
            normalizedPageSize,
            cancellationToken);
    }

    public async Task<ServiceResult<BlockedUserModel>> BlockUserAsync(
        Guid blockerId,
        CreateUserBlockRequest request,
        CancellationToken cancellationToken = default)
    {
        if (request.BlockedUserId == Guid.Empty)
        {
            return ServiceResult.BadRequest<BlockedUserModel>("BlockedUserId is required.");
        }

        if (request.BlockedUserId == blockerId)
        {
            return ServiceResult.BadRequest<BlockedUserModel>("You cannot block yourself.");
        }

        if (!await _unitOfWork.UserBlocks.ActiveUserExistsAsync(request.BlockedUserId, cancellationToken))
        {
            return ServiceResult.NotFound<BlockedUserModel>("User not found.");
        }

        if (await _unitOfWork.UserBlocks.IsBlockedAsync(blockerId, request.BlockedUserId, cancellationToken))
        {
            return ServiceResult.Conflict<BlockedUserModel>("You have already blocked this user.");
        }

        (ServiceResult<BlockedUserModel>? Failure, Guid BlockId) blockOutcome;
        try
        {
            blockOutcome = await _unitOfWork.ExecuteInTransactionAsync(async ct =>
            {
                await _unitOfWork.Users.LockUsersForUpdateAsync(
                    RideMatchHelper.GetOrderedParticipantIds(blockerId, request.BlockedUserId),
                    ct);

                if (!await _unitOfWork.UserBlocks.ActiveUserExistsAsync(request.BlockedUserId, ct))
                {
                    return (
                        Failure: ServiceResult.NotFound<BlockedUserModel>("User not found."),
                        BlockId: Guid.Empty);
                }

                if (await _unitOfWork.UserBlocks.IsBlockedAsync(blockerId, request.BlockedUserId, ct))
                {
                    return (
                        Failure: ServiceResult.Conflict<BlockedUserModel>("You have already blocked this user."),
                        BlockId: Guid.Empty);
                }

                var entity = UserBlock.Create(blockerId, request.BlockedUserId);
                _unitOfWork.UserBlocks.Add(entity);
                await _unitOfWork.SaveChangesAsync(ct);

                return (
                    Failure: (ServiceResult<BlockedUserModel>?)null,
                    BlockId: entity.Id);
            }, cancellationToken);
        }
        catch (UniqueConstraintViolationException)
        {
            return ServiceResult.Conflict<BlockedUserModel>("You have already blocked this user.");
        }

        if (blockOutcome.Failure != null)
        {
            return blockOutcome.Failure;
        }

        // Cleanup runs in a second transaction after committing UserBlock so Transaction 1 only holds
        // leaf-level User locks (preserving TransportNeed/TransportOffer -> Transports -> User lock order),
        // while any concurrent match/waitlist operation either committed before the User lock or sees the
        // committed UserBlock after acquiring the User lock.
        var cleanupOutcome = await _unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            var submittedMatches = await _unitOfWork.Transports.GetSubmittedMatchInfosBetweenUsersAsync(
                blockerId,
                request.BlockedUserId,
                ct);
            IReadOnlyList<ActiveMatchCascadeInfo> cancelledMatches = Array.Empty<ActiveMatchCascadeInfo>();
            if (submittedMatches.Count > 0)
            {
                var cancelledIds = await _unitOfWork.Transports.CancelMatchesAsync(
                    submittedMatches.Select(m => m.TransportId).ToArray(),
                    [ETransportStatus.Submitted],
                    BlockCancellationReason,
                    ct);
                cancelledMatches = submittedMatches
                    .Where(m => cancelledIds.Contains(m.TransportId))
                    .ToList();
            }

            var now = _timeProvider.GetUtcNow().UtcDateTime;
            await _unitOfWork.OfferWaitlists.SoftDeleteBetweenUsersAsync(
                blockerId,
                request.BlockedUserId,
                now,
                ct);

            var hasUpcomingAcceptedRide = await _unitOfWork.Transports.HasUpcomingAcceptedMatchBetweenUsersAsync(
                blockerId,
                request.BlockedUserId,
                now,
                ct);

            await _unitOfWork.SaveChangesAsync(ct);

            return (
                CancelledMatches: cancelledMatches,
                HasUpcomingAcceptedRide: hasUpcomingAcceptedRide);
        }, CancellationToken.None);

        var occurredAt = _timeProvider.GetUtcNow().UtcDateTime;
        foreach (var match in cleanupOutcome.CancelledMatches)
        {
            await _postCommitDispatcher.BroadcastMatchStatusChangedSafelyAsync(
                [match.Passenger.UserId, match.Driver.UserId],
                new MatchStatusChangedEvent(
                    match.TransportId,
                    match.TransportNeedId,
                    match.TransportOfferId,
                    nameof(ETransportStatus.Cancelled),
                    occurredAt),
                _logger,
                CancellationToken.None);
        }

        var dto = await _unitOfWork.UserBlocks.GetDtoByIdAsync(blockOutcome.BlockId, blockerId, CancellationToken.None);
        dto!.HasUpcomingAcceptedRide = cleanupOutcome.HasUpcomingAcceptedRide;
        return ServiceResult.Ok(dto);
    }

    public async Task<ServiceResult> UnblockUserAsync(
        Guid blockerId,
        Guid blockedUserId,
        CancellationToken cancellationToken = default)
    {
        var block = await _unitOfWork.UserBlocks.GetActiveBlockAsync(blockerId, blockedUserId, cancellationToken);
        if (block == null)
        {
            return ServiceResult.NotFound("Block entry not found.");
        }

        _unitOfWork.UserBlocks.Remove(block);
        await _unitOfWork.SaveChangesAsync(cancellationToken);
        return ServiceResult.Ok();
    }
}
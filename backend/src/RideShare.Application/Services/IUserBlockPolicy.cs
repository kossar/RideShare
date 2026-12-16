using RideShare.Application.DTOs.Common;
using RideShare.Application.Interfaces;

namespace RideShare.Application.Services;

public interface IUserBlockPolicy
{
    Task<ServiceResult?> EnsureNotBlockedAsync(
        Guid actingUserId,
        Guid counterpartUserId,
        string blockedByCounterpartMessage,
        string blockedByActorMessage,
        CancellationToken cancellationToken = default);

    Task<ServiceResult<T>?> EnsureNotBlockedAsync<T>(
        Guid actingUserId,
        Guid counterpartUserId,
        string blockedByCounterpartMessage,
        string blockedByActorMessage,
        CancellationToken cancellationToken = default)
        where T : notnull;

    Task<bool> IsMutuallyBlockedAsync(
        Guid firstUserId,
        Guid secondUserId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlySet<Guid>> GetMutuallyBlockedUserIdsAsync(
        Guid actingUserId,
        IReadOnlyCollection<Guid> candidateUserIds,
        CancellationToken cancellationToken = default);
}

public sealed class UserBlockPolicy : IUserBlockPolicy
{
    private readonly IUnitOfWork _unitOfWork;

    public UserBlockPolicy(IUnitOfWork unitOfWork)
    {
        _unitOfWork = unitOfWork;
    }

    public async Task<ServiceResult?> EnsureNotBlockedAsync(
        Guid actingUserId,
        Guid counterpartUserId,
        string blockedByCounterpartMessage,
        string blockedByActorMessage,
        CancellationToken cancellationToken = default)
    {
        if (actingUserId == counterpartUserId)
        {
            return null;
        }

        if (await _unitOfWork.UserBlocks.IsBlockedAsync(counterpartUserId, actingUserId, cancellationToken))
        {
            return ServiceResult.Forbidden(blockedByCounterpartMessage);
        }

        if (await _unitOfWork.UserBlocks.IsBlockedAsync(actingUserId, counterpartUserId, cancellationToken))
        {
            return ServiceResult.Forbidden(blockedByActorMessage);
        }

        return null;
    }

    public async Task<ServiceResult<T>?> EnsureNotBlockedAsync<T>(
        Guid actingUserId,
        Guid counterpartUserId,
        string blockedByCounterpartMessage,
        string blockedByActorMessage,
        CancellationToken cancellationToken = default)
        where T : notnull
    {
        var failure = await EnsureNotBlockedAsync(
            actingUserId,
            counterpartUserId,
            blockedByCounterpartMessage,
            blockedByActorMessage,
            cancellationToken);

        return failure?.ToFailure<T>();
    }

    public async Task<bool> IsMutuallyBlockedAsync(
        Guid firstUserId,
        Guid secondUserId,
        CancellationToken cancellationToken = default)
    {
        if (firstUserId == secondUserId || firstUserId == Guid.Empty || secondUserId == Guid.Empty)
        {
            return false;
        }

        return await _unitOfWork.UserBlocks.IsBlockedAsync(firstUserId, secondUserId, cancellationToken)
               || await _unitOfWork.UserBlocks.IsBlockedAsync(secondUserId, firstUserId, cancellationToken);
    }

    public Task<IReadOnlySet<Guid>> GetMutuallyBlockedUserIdsAsync(
        Guid actingUserId,
        IReadOnlyCollection<Guid> candidateUserIds,
        CancellationToken cancellationToken = default) =>
        _unitOfWork.UserBlocks.GetMutuallyBlockedUserIdsAsync(actingUserId, candidateUserIds, cancellationToken);
}
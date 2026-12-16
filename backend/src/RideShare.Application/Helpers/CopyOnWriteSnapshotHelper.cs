using RideShare.Application.DTOs.Common;
using RideShare.Application.Interfaces;
using RideShare.Domain.Common;

namespace RideShare.Application.Helpers;

public static class CopyOnWriteSnapshotHelper
{
    public static Task<ServiceResult> UpdateAsync<TEntity, TModel>(
        IUnitOfWork unitOfWork,
        ICopyOnWriteRepository<TEntity> repository,
        Guid id,
        Guid userId,
        TModel model,
        string notFoundMessage,
        Func<TEntity, TModel, bool> hasChanged,
        Action<TEntity, TModel> applyUpdate,
        CancellationToken cancellationToken = default)
        where TEntity : DomainEntity, ISnapshotEntity<TEntity>
    {
        return unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            var existing = await repository.GetByIdForUpdateAsync(id, userId, ct);
            if (existing == null)
            {
                return ServiceResult.NotFound(notFoundMessage);
            }

            await repository.LockForUpdateAsync(existing, ct);
            if (existing.IsDeleted || existing.IsSnapshot)
            {
                return ServiceResult.NotFound(notFoundMessage);
            }

            var isReferenced = await repository.IsReferencedByAdOrBookingAsync(existing.Id, ct);
            if (isReferenced && hasChanged(existing, model))
            {
                var snapshot = existing.CreateSnapshotCopyForUser(existing.UserId);
                repository.Add(snapshot);

                applyUpdate(existing, model);
                await unitOfWork.SaveChangesAsync(ct);
                await repository.ReassignReferencesAsync(existing.Id, snapshot.Id, ct);
                return ServiceResult.Ok();
            }

            applyUpdate(existing, model);
            await unitOfWork.SaveChangesAsync(ct);
            return ServiceResult.Ok();
        }, cancellationToken);
    }

    public static Task<ServiceResult> DeleteAsync<TEntity>(
        IUnitOfWork unitOfWork,
        ICopyOnWriteRepository<TEntity> repository,
        Guid id,
        Guid userId,
        string notFoundMessage,
        CancellationToken cancellationToken = default)
        where TEntity : DomainEntity, ISnapshotEntity<TEntity>
    {
        return unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            var existing = await repository.GetByIdForDeleteAsync(id, userId, ct);
            if (existing == null)
            {
                return ServiceResult.NotFound(notFoundMessage);
            }

            await repository.LockForUpdateAsync(existing, ct);
            if (existing.IsDeleted || existing.IsSnapshot)
            {
                return ServiceResult.NotFound(notFoundMessage);
            }

            if (await repository.IsReferencedByAdOrBookingAsync(existing.Id, ct))
            {
                existing.IsSnapshot = true;
            }
            else
            {
                repository.Remove(existing);
            }

            await unitOfWork.SaveChangesAsync(ct);
            return ServiceResult.Ok();
        }, cancellationToken);
    }
}
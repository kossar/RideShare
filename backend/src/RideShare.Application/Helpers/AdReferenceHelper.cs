using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Location;
using RideShare.Application.DTOs.Vehicle;
using RideShare.Application.Interfaces;
using RideShare.Application.Mappings;
using RideShare.Domain.Entities;

namespace RideShare.Application.Helpers;

public static class AdReferenceHelper
{
    public static async Task<ServiceResult<TDto>?> ValidateAdPostingEligibilityAsync<TDto>(
        IUnitOfWork unitOfWork,
        Guid userId,
        DateTime utcNow,
        string emailVerificationMessage,
        CancellationToken cancellationToken)
        where TDto : notnull
    {
        if (!await unitOfWork.Users.IsEmailConfirmedAsync(userId, cancellationToken))
        {
            return ServiceResult.Forbidden<TDto>(
                emailVerificationMessage,
                ApiErrorCode.EmailVerificationRequired);
        }

        var cooldownUntil = await unitOfWork.Users.GetNoShowCooldownUntilAsync(userId, cancellationToken);
        if (NoShowPolicyHelper.IsCooldownActive(cooldownUntil, utcNow))
        {
            return ServiceResult.Forbidden<TDto>(
                NoShowPolicyHelper.FormatCooldownRestrictionMessage(cooldownUntil!.Value),
                ApiErrorCode.NoShowCooldown);
        }

        return null;
    }

    public static async Task<ServiceResult<TDto>?> LockAndEnsureActingUserActiveAsync<TDto>(
        IUnitOfWork unitOfWork,
        Guid userId,
        CancellationToken cancellationToken)
        where TDto : notnull
    {
        await unitOfWork.Users.LockUsersForUpdateAsync([userId], cancellationToken);
        if (!await unitOfWork.Users.IsActiveAsync(userId, cancellationToken))
        {
            return ServiceResult.Unauthorized<TDto>("Your account is not active.");
        }

        return null;
    }

    public static (Guid LocationId, Location? SnapshotLocation) ResolveClonedLocation(
        Location sourceLocation,
        Guid userId)
    {
        if (CanReuseClonedLocation(sourceLocation, userId))
        {
            return (sourceLocation.Id, null);
        }

        return (Guid.Empty, sourceLocation.CreateSnapshotCopyForUser(userId));
    }

    public static (Guid VehicleId, Vehicle? SnapshotVehicle) ResolveClonedVehicle(
        Vehicle sourceVehicle,
        Guid userId)
    {
        if (CanReuseClonedVehicle(sourceVehicle, userId))
        {
            return (sourceVehicle.Id, null);
        }

        return (Guid.Empty, sourceVehicle.CreateSnapshotCopyForUser(userId));
    }

    public static async Task<((Guid LocationId, Location? SnapshotLocation) Start, (Guid LocationId, Location? SnapshotLocation) Destination)>
        LockAndResolveClonedLocationsAsync(
            IUnitOfWork unitOfWork,
            Location sourceStartLocation,
            Location sourceDestinationLocation,
            Guid userId,
            CancellationToken cancellationToken)
    {
        var candidateStartId = CanReuseClonedLocation(sourceStartLocation, userId)
            ? sourceStartLocation.Id
            : (Guid?)null;
        var candidateDestId = CanReuseClonedLocation(sourceDestinationLocation, userId)
            ? sourceDestinationLocation.Id
            : (Guid?)null;

        var (lockedStart, lockedDest) = await TryLockActiveLocationsAsync(
            unitOfWork,
            userId,
            candidateStartId,
            candidateDestId,
            cancellationToken);

        return (
            ResolveLockedClonedLocation(sourceStartLocation, lockedStart, userId),
            ResolveLockedClonedLocation(sourceDestinationLocation, lockedDest, userId));
    }

    public static async Task<(Guid VehicleId, Vehicle? SnapshotVehicle)> LockAndResolveClonedVehicleAsync(
        IUnitOfWork unitOfWork,
        Vehicle sourceVehicle,
        Guid userId,
        CancellationToken cancellationToken)
    {
        if (!CanReuseClonedVehicle(sourceVehicle, userId))
        {
            return (Guid.Empty, sourceVehicle.CreateSnapshotCopyForUser(userId));
        }

        var lockedVehicle = await LockActiveVehicleAsync(
            unitOfWork,
            sourceVehicle.Id,
            userId,
            cancellationToken);

        if (lockedVehicle != null && !EntityComparisonHelper.HasVehicleChanged(sourceVehicle, lockedVehicle))
        {
            return (lockedVehicle.Id, null);
        }

        return (Guid.Empty, sourceVehicle.CreateSnapshotCopyForUser(userId));
    }

    private static bool CanReuseClonedLocation(Location sourceLocation, Guid userId) =>
        sourceLocation.Id != Guid.Empty
        && !sourceLocation.IsDeleted
        && !sourceLocation.IsSnapshot
        && sourceLocation.UserId == userId;

    private static bool CanReuseClonedVehicle(Vehicle sourceVehicle, Guid userId) =>
        sourceVehicle.Id != Guid.Empty
        && !sourceVehicle.IsDeleted
        && !sourceVehicle.IsSnapshot
        && sourceVehicle.UserId == userId;

    private static (Guid LocationId, Location? SnapshotLocation) ResolveLockedClonedLocation(
        Location sourceLocation,
        Location? lockedLocation,
        Guid userId)
    {
        if (lockedLocation != null && !EntityComparisonHelper.HasLocationChanged(sourceLocation, lockedLocation))
        {
            return (lockedLocation.Id, null);
        }

        return (Guid.Empty, sourceLocation.CreateSnapshotCopyForUser(userId));
    }
    public static async Task<Location?> LockActiveLocationAsync(
        IUnitOfWork unitOfWork,
        Guid locationId,
        Guid userId,
        CancellationToken cancellationToken)
    {
        if (locationId == Guid.Empty)
        {
            return null;
        }

        var location = await unitOfWork.Locations.GetByIdForUpdateAsync(locationId, userId, cancellationToken);
        if (location == null)
        {
            return null;
        }

        await unitOfWork.Locations.LockForUpdateAsync(location, cancellationToken);
        return location.IsDeleted || location.IsSnapshot ? null : location;
    }

    public static async Task<(bool Found, Location? StartLocation, Location? DestinationLocation)> LockActiveLocationsAsync(
        IUnitOfWork unitOfWork,
        Guid userId,
        Guid? startLocationId,
        Guid? destinationLocationId,
        CancellationToken cancellationToken)
    {
        Location? start = null;
        Location? dest = null;

        if (startLocationId.HasValue && destinationLocationId.HasValue)
        {
            if (startLocationId.Value == destinationLocationId.Value)
            {
                var shared = await LockActiveLocationAsync(unitOfWork, startLocationId.Value, userId, cancellationToken);
                return shared == null ? (false, null, null) : (true, shared, shared);
            }

            // Acquire row locks in deterministic ID order to avoid deadlocks.
            if (startLocationId.Value.CompareTo(destinationLocationId.Value) < 0)
            {
                start = await LockActiveLocationAsync(unitOfWork, startLocationId.Value, userId, cancellationToken);
                if (start == null)
                {
                    return (false, null, null);
                }

                dest = await LockActiveLocationAsync(unitOfWork, destinationLocationId.Value, userId, cancellationToken);
                if (dest == null)
                {
                    return (false, null, null);
                }
            }
            else
            {
                dest = await LockActiveLocationAsync(unitOfWork, destinationLocationId.Value, userId, cancellationToken);
                if (dest == null)
                {
                    return (false, null, null);
                }

                start = await LockActiveLocationAsync(unitOfWork, startLocationId.Value, userId, cancellationToken);
                if (start == null)
                {
                    return (false, null, null);
                }
            }

            return (true, start, dest);
        }

        if (startLocationId.HasValue)
        {
            start = await LockActiveLocationAsync(unitOfWork, startLocationId.Value, userId, cancellationToken);
            if (start == null)
            {
                return (false, null, null);
            }
        }

        if (destinationLocationId.HasValue)
        {
            dest = await LockActiveLocationAsync(unitOfWork, destinationLocationId.Value, userId, cancellationToken);
            if (dest == null)
            {
                return (false, null, null);
            }
        }

        return (true, start, dest);
    }

    /// <summary>
    /// Attempts to lock up to two requested saved locations in deterministic ascending ID order
    /// without failing early when one is missing, deleted, or a snapshot (for example, when an ad
    /// update echoes back an unchanged snapshot location ID while changing the other endpoint).
    /// </summary>
    public static async Task<(Location? StartLocation, Location? DestinationLocation)> TryLockActiveLocationsAsync(
        IUnitOfWork unitOfWork,
        Guid userId,
        Guid? startLocationId,
        Guid? destinationLocationId,
        CancellationToken cancellationToken)
    {
        Location? start = null;
        Location? dest = null;

        if (startLocationId.HasValue && destinationLocationId.HasValue)
        {
            if (startLocationId.Value == destinationLocationId.Value)
            {
                var shared = await LockActiveLocationAsync(unitOfWork, startLocationId.Value, userId, cancellationToken);
                return (shared, shared);
            }

            // Acquire row locks in deterministic ID order to avoid deadlocks.
            if (startLocationId.Value.CompareTo(destinationLocationId.Value) < 0)
            {
                start = await LockActiveLocationAsync(unitOfWork, startLocationId.Value, userId, cancellationToken);
                dest = await LockActiveLocationAsync(unitOfWork, destinationLocationId.Value, userId, cancellationToken);
            }
            else
            {
                dest = await LockActiveLocationAsync(unitOfWork, destinationLocationId.Value, userId, cancellationToken);
                start = await LockActiveLocationAsync(unitOfWork, startLocationId.Value, userId, cancellationToken);
            }

            return (start, dest);
        }

        if (startLocationId.HasValue)
        {
            start = await LockActiveLocationAsync(unitOfWork, startLocationId.Value, userId, cancellationToken);
        }

        if (destinationLocationId.HasValue)
        {
            dest = await LockActiveLocationAsync(unitOfWork, destinationLocationId.Value, userId, cancellationToken);
        }

        return (start, dest);
    }

    public static async Task<Vehicle?> LockActiveVehicleAsync(
        IUnitOfWork unitOfWork,
        Guid vehicleId,
        Guid userId,
        CancellationToken cancellationToken)
    {
        if (vehicleId == Guid.Empty)
        {
            return null;
        }

        var vehicle = await unitOfWork.Vehicles.GetByIdForUpdateAsync(vehicleId, userId, cancellationToken);
        if (vehicle == null)
        {
            return null;
        }

        await unitOfWork.Vehicles.LockForUpdateAsync(vehicle, cancellationToken);
        return vehicle.IsDeleted || vehicle.IsSnapshot ? null : vehicle;
    }

    public static (bool Found, bool Changed, Location? Location) ResolvePreLockedUpdatedLocation(
        IUnitOfWork unitOfWork,
        Guid userId,
        Location? existingLocation,
        Guid existingLocationId,
        Guid? requestedLocationId,
        Location? preLockedLocation,
        CreateUpdateLocationModel? requestedInlineLocation)
    {
        if (requestedLocationId.HasValue && requestedLocationId.Value != existingLocationId)
        {
            if (preLockedLocation == null || preLockedLocation.Id != requestedLocationId.Value)
            {
                return (false, false, null);
            }

            return (true, EntityComparisonHelper.HasLocationChanged(existingLocation, preLockedLocation), preLockedLocation);
        }

        if (requestedInlineLocation != null && EntityComparisonHelper.HasLocationChanged(existingLocation, requestedInlineLocation))
        {
            var clonedEntity = requestedInlineLocation.ToEntity(userId, isSnapshot: true);
            clonedEntity.Id = Guid.Empty;
            var added = unitOfWork.Locations.Add(clonedEntity);
            return (true, true, added);
        }

        return (true, false, null);
    }

    public static (bool Found, bool Changed, Vehicle? Vehicle) ResolvePreLockedUpdatedVehicle(
        IUnitOfWork unitOfWork,
        Guid userId,
        Vehicle? existingVehicle,
        Guid existingVehicleId,
        Guid? requestedVehicleId,
        Vehicle? preLockedVehicle,
        CreateUpdateVehicleModel? requestedInlineVehicle)
    {
        if (requestedVehicleId.HasValue && requestedVehicleId.Value != existingVehicleId)
        {
            if (preLockedVehicle == null || preLockedVehicle.Id != requestedVehicleId.Value)
            {
                return (false, false, null);
            }

            return (true, EntityComparisonHelper.HasVehicleChanged(existingVehicle, preLockedVehicle), preLockedVehicle);
        }

        if (requestedInlineVehicle != null && EntityComparisonHelper.HasVehicleChanged(existingVehicle, requestedInlineVehicle, compareDefaultSeatCount: false))
        {
            var clonedEntity = requestedInlineVehicle.ToEntity(userId, isSnapshot: true);
            clonedEntity.Id = Guid.Empty;
            var added = unitOfWork.Vehicles.Add(clonedEntity);
            return (true, true, added);
        }

        return (true, false, null);
    }

    public static bool AreResolvedLocationsIdentical(
        Location? resolvedStart,
        CreateUpdateLocationModel? inlineStart,
        Location? resolvedDest,
        CreateUpdateLocationModel? inlineDest)
    {
        if (resolvedStart != null && resolvedDest != null)
        {
            return EntityComparisonHelper.AreLocationsIdentical(resolvedStart, resolvedDest);
        }

        if (resolvedStart != null && inlineDest != null)
        {
            return EntityComparisonHelper.AreLocationsIdentical(resolvedStart, inlineDest);
        }

        if (resolvedDest != null && inlineStart != null)
        {
            return EntityComparisonHelper.AreLocationsIdentical(resolvedDest, inlineStart);
        }

        return EntityComparisonHelper.AreLocationsIdentical(inlineStart, inlineDest);
    }
}
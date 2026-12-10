using RideShare.Application.DTOs.Location;
using RideShare.Application.DTOs.Vehicle;
using RideShare.Application.Interfaces;
using RideShare.Application.Mappings;
using RideShare.Domain.Entities;

namespace RideShare.Application.Helpers;

public static class AdReferenceHelper
{
    public static async Task<(bool Found, bool Changed, Location? Location)> ResolveUpdatedLocationAsync(
        IUnitOfWork unitOfWork,
        Guid userId,
        Location? existingLocation,
        Guid existingLocationId,
        Guid? requestedLocationId,
        CreateUpdateLocationModel? requestedInlineLocation,
        CancellationToken cancellationToken)
    {
        if (requestedLocationId.HasValue && requestedLocationId.Value != existingLocationId)
        {
            if (requestedLocationId.Value == Guid.Empty
                || !await unitOfWork.Locations.ExistsAsync(requestedLocationId.Value, userId, cancellationToken))
            {
                return (false, false, null);
            }

            var target = await unitOfWork.Locations.GetByIdForUpdateAsync(requestedLocationId.Value, userId, cancellationToken);
            if (target == null)
            {
                return (false, false, null);
            }

            return (true, EntityComparisonHelper.HasLocationChanged(existingLocation, target), target);
        }

        if (requestedInlineLocation != null && EntityComparisonHelper.HasLocationChanged(existingLocation, requestedInlineLocation))
        {
            var clonedEntity = requestedInlineLocation.ToEntity(userId);
            clonedEntity.Id = Guid.Empty;
            var added = unitOfWork.Locations.Add(clonedEntity);
            return (true, true, added);
        }

        return (true, false, null);
    }

    public static async Task<(bool Found, bool Changed, Vehicle? Vehicle)> ResolveUpdatedVehicleAsync(
        IUnitOfWork unitOfWork,
        Guid userId,
        Vehicle? existingVehicle,
        Guid existingVehicleId,
        Guid? requestedVehicleId,
        CreateUpdateVehicleModel? requestedInlineVehicle,
        CancellationToken cancellationToken)
    {
        if (requestedVehicleId.HasValue && requestedVehicleId.Value != existingVehicleId)
        {
            if (requestedVehicleId.Value == Guid.Empty
                || !await unitOfWork.Vehicles.ExistsAsync(requestedVehicleId.Value, userId, cancellationToken))
            {
                return (false, false, null);
            }

            var target = await unitOfWork.Vehicles.GetByIdForUpdateAsync(requestedVehicleId.Value, userId, cancellationToken);
            if (target == null)
            {
                return (false, false, null);
            }

            return (true, EntityComparisonHelper.HasVehicleChanged(existingVehicle, target), target);
        }

        if (requestedInlineVehicle != null && EntityComparisonHelper.HasVehicleChanged(existingVehicle, requestedInlineVehicle))
        {
            var clonedEntity = requestedInlineVehicle.ToEntity(userId);
            clonedEntity.Id = Guid.Empty;
            var added = unitOfWork.Vehicles.Add(clonedEntity);
            return (true, true, added);
        }

        return (true, false, null);
    }
}
using RideShare.Application.DTOs.Location;
using RideShare.Application.DTOs.Vehicle;
using RideShare.Domain.Entities;

namespace RideShare.Application.Helpers;

public static class EntityComparisonHelper
{
    public static bool HasLocationChanged(Location? existing, CreateUpdateLocationModel incoming)
    {
        return HasLocationChanged(
            existing,
            incoming.Country,
            incoming.Province,
            incoming.City,
            incoming.Address,
            incoming.Description,
            incoming.Latitude,
            incoming.Longitude);
    }

    public static bool HasLocationChanged(Location? existing, Location incoming)
    {
        return HasLocationChanged(
            existing,
            incoming.Country,
            incoming.Province,
            incoming.City,
            incoming.Address,
            incoming.Description,
            incoming.Coordinates?.Latitude,
            incoming.Coordinates?.Longitude);
    }

    private static bool HasLocationChanged(
        Location? existing,
        string country,
        string? province,
        string city,
        string address,
        string? description,
        double? latitude,
        double? longitude)
    {
        if (existing == null)
        {
            return true;
        }

        return !string.Equals(existing.Country, country, StringComparison.Ordinal)
               || !string.Equals(existing.Province, province, StringComparison.Ordinal)
               || !string.Equals(existing.City, city, StringComparison.Ordinal)
               || !string.Equals(existing.Address, address, StringComparison.Ordinal)
               || !string.Equals(existing.Description, description, StringComparison.Ordinal)
               || existing.Coordinates?.Latitude != latitude
               || existing.Coordinates?.Longitude != longitude;
    }

    public static bool HasVehicleChanged(
        Vehicle? existing,
        IVehicleRequest incoming,
        bool compareDefaultSeatCount = true)
    {
        return HasVehicleChanged(
            existing,
            incoming.Make,
            incoming.Model,
            incoming.Number,
            incoming.Color,
            incoming.DefaultSeatCount,
            compareDefaultSeatCount);
    }

    public static bool HasVehicleChanged(
        Vehicle? existing,
        VehicleModel incoming,
        bool compareDefaultSeatCount = true)
    {
        return HasVehicleChanged(
            existing,
            incoming.Make,
            incoming.Model,
            incoming.Number,
            incoming.Color,
            incoming.DefaultSeatCount,
            compareDefaultSeatCount);
    }

    public static bool HasVehicleChanged(
        Vehicle? existing,
        Vehicle incoming,
        bool compareDefaultSeatCount = true)
    {
        return HasVehicleChanged(
            existing,
            incoming.Make,
            incoming.Model,
            incoming.Number,
            incoming.Color,
            incoming.DefaultSeatCount,
            compareDefaultSeatCount);
    }

    private static bool HasVehicleChanged(
        Vehicle? existing,
        string? make,
        string? model,
        string? number,
        string? color,
        int? defaultSeatCount,
        bool compareDefaultSeatCount)
    {
        if (existing == null)
        {
            return true;
        }

        return !string.Equals(existing.Make, make, StringComparison.Ordinal)
               || !string.Equals(existing.Model, model, StringComparison.Ordinal)
               || !string.Equals(existing.Number, number, StringComparison.Ordinal)
               || !string.Equals(NormalizeOptional(existing.Color), NormalizeOptional(color), StringComparison.Ordinal)
               || (compareDefaultSeatCount && existing.DefaultSeatCount != defaultSeatCount);
    }

    private static string? NormalizeOptional(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    public static bool AreCoordinatesIdentical(
        double? lat1,
        double? lng1,
        double? lat2,
        double? lng2)
    {
        if (!lat1.HasValue || !lng1.HasValue || !lat2.HasValue || !lng2.HasValue)
        {
            return false;
        }

        if (!double.IsFinite(lat1.Value) || !double.IsFinite(lng1.Value)
            || !double.IsFinite(lat2.Value) || !double.IsFinite(lng2.Value))
        {
            return false;
        }

        return Math.Abs(lat1.Value - lat2.Value) < 1e-6
               && Math.Abs(lng1.Value - lng2.Value) < 1e-6;
    }

    public static bool AreLocationsIdentical(CreateUpdateLocationModel? a, CreateUpdateLocationModel? b)
    {
        if (a == null || b == null)
        {
            return false;
        }

        // Inline CreateUpdateLocationModel.Id is ignored by mapping (anti-UUID-oracle hardening),
        // so only saved Location entity IDs and outer *LocationId fields are compared by ID.
        return AreLocationsIdentical(
            Guid.Empty,
            a.Country,
            a.City,
            a.Address,
            a.Latitude,
            a.Longitude,
            Guid.Empty,
            b.Country,
            b.City,
            b.Address,
            b.Latitude,
            b.Longitude);
    }

    public static bool AreLocationsIdentical(Location? a, CreateUpdateLocationModel? b)
    {
        if (a == null || b == null)
        {
            return false;
        }

        return AreLocationsIdentical(
            a.Id,
            a.Country,
            a.City,
            a.Address,
            a.Coordinates?.Latitude,
            a.Coordinates?.Longitude,
            Guid.Empty,
            b.Country,
            b.City,
            b.Address,
            b.Latitude,
            b.Longitude);
    }

    public static bool AreLocationsIdentical(Location? a, Location? b)
    {
        if (a == null || b == null)
        {
            return false;
        }

        return AreLocationsIdentical(
            a.Id,
            a.Country,
            a.City,
            a.Address,
            a.Coordinates?.Latitude,
            a.Coordinates?.Longitude,
            b.Id,
            b.Country,
            b.City,
            b.Address,
            b.Coordinates?.Latitude,
            b.Coordinates?.Longitude);
    }

    public static bool HaveDistinctRequestLocations(
        Guid? startLocationId,
        Guid? destinationLocationId,
        CreateUpdateLocationModel? startLocation,
        CreateUpdateLocationModel? destinationLocation)
    {
        if (startLocationId.HasValue && destinationLocationId.HasValue)
        {
            if (startLocationId.Value == destinationLocationId.Value)
            {
                return false;
            }

            // Distinct saved IDs take precedence over stale inline DTOs; resolved entities are checked in the service layer.
            return true;
        }

        if (startLocation != null && destinationLocation != null)
        {
            return !AreLocationsIdentical(startLocation, destinationLocation);
        }

        return true;
    }

    private static bool AreLocationsIdentical(
        Guid idA,
        string? countryA,
        string? cityA,
        string? addressA,
        double? latA,
        double? lngA,
        Guid idB,
        string? countryB,
        string? cityB,
        string? addressB,
        double? latB,
        double? lngB)
    {
        if (idA != Guid.Empty && idB != Guid.Empty && idA == idB)
        {
            return true;
        }

        if (AreCoordinatesIdentical(latA, lngA, latB, lngB))
        {
            return true;
        }

        if (string.IsNullOrWhiteSpace(countryA) || string.IsNullOrWhiteSpace(countryB)
            || string.IsNullOrWhiteSpace(cityA) || string.IsNullOrWhiteSpace(cityB)
            || string.IsNullOrWhiteSpace(addressA) || string.IsNullOrWhiteSpace(addressB))
        {
            return false;
        }

        return string.Equals(countryA.Trim(), countryB.Trim(), StringComparison.OrdinalIgnoreCase)
               && string.Equals(cityA.Trim(), cityB.Trim(), StringComparison.OrdinalIgnoreCase)
               && string.Equals(addressA.Trim(), addressB.Trim(), StringComparison.OrdinalIgnoreCase);
    }
}
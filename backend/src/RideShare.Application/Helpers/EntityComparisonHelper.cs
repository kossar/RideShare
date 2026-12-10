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
            incoming.Address ?? string.Empty,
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
            incoming.Latitude,
            incoming.Longitude);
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
               || existing.Latitude != latitude
               || existing.Longitude != longitude;
    }

    public static bool HasVehicleChanged(Vehicle? existing, CreateUpdateVehicleModel incoming)
    {
        return HasVehicleChanged(existing, incoming.Make, incoming.Model, incoming.Number ?? string.Empty);
    }

    public static bool HasVehicleChanged(Vehicle? existing, VehicleModel incoming)
    {
        return HasVehicleChanged(existing, incoming.Make, incoming.Model, incoming.Number);
    }

    public static bool HasVehicleChanged(Vehicle? existing, Vehicle incoming)
    {
        return HasVehicleChanged(existing, incoming.Make, incoming.Model, incoming.Number);
    }

    private static bool HasVehicleChanged(Vehicle? existing, string? make, string? model, string? number)
    {
        if (existing == null)
        {
            return true;
        }

        return !string.Equals(existing.Make, make, StringComparison.Ordinal)
               || !string.Equals(existing.Model, model, StringComparison.Ordinal)
               || !string.Equals(existing.Number, number, StringComparison.Ordinal);
    }
}
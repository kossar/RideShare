using RideShare.Domain.Enums;

namespace RideShare.Domain.Common;

public interface IRidePreferences
{
    ELuggageSize? LuggageSize { get; set; }
    bool? PetsAllowed { get; set; }
    bool? SmokingAllowed { get; set; }
    bool? FlexiblePickup { get; set; }
}
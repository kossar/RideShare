using RideShare.Domain.Common;
using RideShare.Domain.Enums;
using RideShare.Domain.Identity;
using RideShare.Domain.ValueObjects;

namespace RideShare.Domain.Entities;

public class SavedAlert : DomainEntity, IRidePreferences
{
    public Guid UserId { get; private set; }
    public User? User { get; set; }
    public EAlertAdType AdType { get; private set; }
    public string? OriginCity { get; set; }
    public string? DestinationCity { get; set; }
    public DateTime? FromDate { get; private set; }
    public DateTime? ToDate { get; private set; }
    public bool IsToDateWholeDay { get; private set; }
    public decimal? MaxPrice { get; set; }
    public int? MinSeats { get; set; }
    public ELuggageSize? LuggageSize { get; set; }
    public bool? PetsAllowed { get; set; }
    public bool? SmokingAllowed { get; set; }
    public bool? FlexiblePickup { get; set; }
    public bool IsActive { get; set; } = true;

    private SavedAlert()
    {
    }

    public static SavedAlert Create(
        Guid userId,
        EAlertAdType adType,
        string? originCity,
        string? destinationCity,
        AlertDateWindow? dateWindow = null,
        decimal? maxPrice = null,
        int? minSeats = null,
        ELuggageSize? luggageSize = null,
        bool? petsAllowed = null,
        bool? smokingAllowed = null,
        bool? flexiblePickup = null,
        bool isActive = true)
    {
        if (userId == Guid.Empty)
        {
            throw new ArgumentException("UserId cannot be empty.", nameof(userId));
        }

        var alert = new SavedAlert
        {
            UserId = userId,
            IsActive = isActive
        };
        alert.UpdateCriteria(
            adType,
            originCity,
            destinationCity,
            dateWindow ?? AlertDateWindow.Unbounded,
            maxPrice,
            minSeats,
            luggageSize,
            petsAllowed,
            smokingAllowed,
            flexiblePickup);
        return alert;
    }

    public void UpdateCriteria(
        EAlertAdType adType,
        string? originCity,
        string? destinationCity,
        AlertDateWindow dateWindow,
        decimal? maxPrice,
        int? minSeats,
        ELuggageSize? luggageSize,
        bool? petsAllowed,
        bool? smokingAllowed,
        bool? flexiblePickup)
    {
        if (!Enum.IsDefined(adType))
        {
            throw new ArgumentOutOfRangeException(nameof(adType), adType, $"Unsupported alert ad type '{adType}'.");
        }

        ArgumentNullException.ThrowIfNull(dateWindow);

        AdType = adType;
        OriginCity = NormalizeOptionalCity(originCity);
        DestinationCity = NormalizeOptionalCity(destinationCity);
        SetDateWindow(dateWindow);
        MaxPrice = maxPrice;
        MinSeats = minSeats;
        LuggageSize = luggageSize;
        PetsAllowed = petsAllowed;
        SmokingAllowed = smokingAllowed;
        FlexiblePickup = flexiblePickup;
    }

    public AlertDateWindow GetDateWindow() =>
        AlertDateWindow.FromPersisted(FromDate, ToDate, IsToDateWholeDay);

    public void SetDateWindow(AlertDateWindow dateWindow)
    {
        ArgumentNullException.ThrowIfNull(dateWindow);
        FromDate = dateWindow.FromDate;
        ToDate = dateWindow.ToDate;
        IsToDateWholeDay = dateWindow.IsToDateWholeDay;
    }

    public static bool TryParseAdType(string? raw, out EAlertAdType adType)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            adType = default;
            return false;
        }

        var trimmed = raw.Trim();
        if (string.Equals(trimmed, nameof(EAlertAdType.Offer), StringComparison.OrdinalIgnoreCase))
        {
            adType = EAlertAdType.Offer;
            return true;
        }

        if (string.Equals(trimmed, nameof(EAlertAdType.Need), StringComparison.OrdinalIgnoreCase))
        {
            adType = EAlertAdType.Need;
            return true;
        }

        if (string.Equals(trimmed, nameof(EAlertAdType.Any), StringComparison.OrdinalIgnoreCase))
        {
            adType = EAlertAdType.Any;
            return true;
        }

        adType = default;
        return false;
    }

    public static EAlertAdType ParseAdType(string? raw)
    {
        if (TryParseAdType(raw, out var adType))
        {
            return adType;
        }

        throw new ArgumentException(
            $"Invalid alert ad type '{raw}'. Expected 'Offer', 'Need', or 'Any'.",
            nameof(raw));
    }

    private static string? NormalizeOptionalCity(string? raw) =>
        string.IsNullOrWhiteSpace(raw) ? null : raw.Trim();
}
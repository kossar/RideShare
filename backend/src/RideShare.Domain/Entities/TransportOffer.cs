using RideShare.Domain.Common;
using RideShare.Domain.Enums;
using RideShare.Domain.Identity;
using RideShare.Domain.ValueObjects;

namespace RideShare.Domain.Entities;

public class TransportOffer : DomainEntity, IRidePreferences, IUserOwned, IHasStartAt
{
    public const int MaxPaymentInstructionsLength = 300;

    public Guid UserId { get; set; }
    public User? User { get; set; }
    public Guid StartLocationId { get; set; }
    public Location? StartLocation { get; set; }
    public Guid DestinationLocationId { get; set; }
    public Location? DestinationLocation { get; set; }
    public Guid? ScheduleId { get; set; }
    public Schedule? Schedule { get; set; }
    public Guid VehicleId { get; set; }
    public Vehicle? Vehicle { get; set; }
    public int AvailableSeatCount { get; set; }
    public decimal Price { get; set; }
    public bool AcceptsCash { get; private set; }
    public bool AcceptsBankTransfer { get; private set; }
    public string? PaymentInstructions { get; private set; }
    public bool IsAd { get; set; }
    public string? Description { get; set; }
    public DateTime StartAt { get; set; }
    public ELuggageSize? LuggageSize { get; set; }
    public bool? PetsAllowed { get; set; }
    public bool? SmokingAllowed { get; set; }
    public bool? FlexiblePickup { get; set; }
    public bool InstantBookEnabled { get; set; }
    public bool InstantBookVerifiedOnly { get; set; }
    public bool InstantBookExcludeRecentNoShows { get; set; }
    public decimal? InstantBookMinRating { get; set; }
    public double? LiveLatitude { get; private set; }
    public double? LiveLongitude { get; private set; }
    public double? LiveHeading { get; private set; }
    public DateTime? LiveLocationUpdatedAtUtc { get; private set; }
    public DateTime? LiveLocationExpiresAtUtc { get; private set; }

    public ICollection<Transport>? Transports { get; set; }
    public ICollection<TransportOfferStop>? StopLocations { get; set; }

    public IReadOnlyList<EPaymentMethod> GetAcceptedPaymentMethods()
    {
        var methods = new List<EPaymentMethod>(2);
        if (AcceptsCash)
        {
            methods.Add(EPaymentMethod.Cash);
        }

        if (AcceptsBankTransfer)
        {
            methods.Add(EPaymentMethod.BankTransfer);
        }

        return methods;
    }

    public void ConfigurePayment(
        decimal price,
        IEnumerable<EPaymentMethod>? acceptedPaymentMethods,
        string? paymentInstructions)
    {
        if (price < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(price), price, "Price cannot be negative.");
        }

        var distinctMethods = acceptedPaymentMethods?.Distinct().ToList() ?? new List<EPaymentMethod>();
        foreach (var method in distinctMethods)
        {
            if (!Enum.IsDefined(method))
            {
                throw new ArgumentOutOfRangeException(
                    nameof(acceptedPaymentMethods),
                    method,
                    $"Unsupported payment method '{method}'.");
            }
        }

        if (price > 0 && distinctMethods.Count == 0)
        {
            throw new ArgumentException(
                "At least one accepted payment method is required when price is greater than 0.",
                nameof(acceptedPaymentMethods));
        }

        var trimmedInstructions = string.IsNullOrWhiteSpace(paymentInstructions)
            ? null
            : paymentInstructions.Trim();

        if (trimmedInstructions != null && trimmedInstructions.Length > MaxPaymentInstructionsLength)
        {
            throw new ArgumentException(
                $"PaymentInstructions cannot exceed {MaxPaymentInstructionsLength} characters.",
                nameof(paymentInstructions));
        }

        AcceptsCash = distinctMethods.Contains(EPaymentMethod.Cash);
        AcceptsBankTransfer = distinctMethods.Contains(EPaymentMethod.BankTransfer);
        PaymentInstructions = trimmedInstructions;
    }

    public void UpdateLiveLocation(LiveDriverLocation location)
    {
        ArgumentNullException.ThrowIfNull(location);
        LiveLatitude = location.Latitude;
        LiveLongitude = location.Longitude;
        LiveHeading = location.Heading;
        LiveLocationUpdatedAtUtc = location.UpdatedAtUtc;
        LiveLocationExpiresAtUtc = location.ExpiresAtUtc;
    }

    public void ClearLiveLocation()
    {
        LiveLatitude = null;
        LiveLongitude = null;
        LiveHeading = null;
        LiveLocationUpdatedAtUtc = null;
        LiveLocationExpiresAtUtc = null;
    }

    public LiveDriverLocation? GetActiveLiveLocation(DateTime utcNow) =>
        LiveDriverLocation.FromPersisted(
            LiveLatitude,
            LiveLongitude,
            LiveHeading,
            LiveLocationUpdatedAtUtc,
            LiveLocationExpiresAtUtc,
            utcNow);
}
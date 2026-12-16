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
    public bool InstantBookEnabled { get; private set; }
    public bool InstantBookVerifiedOnly { get; private set; }
    public bool InstantBookExcludeRecentNoShows { get; private set; }
    public decimal? InstantBookMinRating { get; private set; }
    public double? LiveLatitude { get; private set; }
    public double? LiveLongitude { get; private set; }
    public double? LiveHeading { get; private set; }
    public DateTime? LiveLocationUpdatedAtUtc { get; private set; }
    public DateTime? LiveLocationExpiresAtUtc { get; private set; }

    public ICollection<Transport>? Transports { get; set; }
    public ICollection<TransportOfferStop>? StopLocations { get; set; }
    public ICollection<OfferWaitlistEntry>? WaitlistEntries { get; set; }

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

    public InstantBookPolicy GetInstantBookPolicy() =>
        InstantBookPolicy.FromPersisted(
            InstantBookEnabled,
            InstantBookVerifiedOnly,
            InstantBookExcludeRecentNoShows,
            InstantBookMinRating);

    public void ConfigureInstantBook(InstantBookPolicy policy)
    {
        ArgumentNullException.ThrowIfNull(policy);
        InstantBookEnabled = policy.Enabled;
        InstantBookVerifiedOnly = policy.Enabled && policy.VerifiedOnly;
        InstantBookExcludeRecentNoShows = policy.Enabled && policy.ExcludeRecentNoShows;
        InstantBookMinRating = policy.Enabled ? policy.MinRating : null;
    }

    public void ConfigureInstantBook(
        bool enabled,
        bool verifiedOnly = false,
        bool excludeRecentNoShows = false,
        decimal? minRating = null) =>
        ConfigureInstantBook(InstantBookPolicy.Create(enabled, verifiedOnly, excludeRecentNoShows, minRating));

    public TransportOffer CloneAsActiveAd(
        Guid ownerUserId,
        DateTime startAtUtc,
        bool reverseRoute,
        bool copyStopLocations,
        Guid startLocationId,
        Location? startLocation,
        Guid destinationLocationId,
        Location? destinationLocation,
        Guid vehicleId,
        Vehicle? vehicle)
    {
        var clonedStops = new List<TransportOfferStop>();
        if (copyStopLocations && StopLocations != null)
        {
            var orderedStops = StopLocations
                .Where(s => !s.IsDeleted)
                .OrderBy(s => s.OrderIndex)
                .ToList();
            if (reverseRoute)
            {
                orderedStops.Reverse();
            }

            for (var i = 0; i < orderedStops.Count; i++)
            {
                var stop = orderedStops[i];
                clonedStops.Add(new TransportOfferStop
                {
                    Id = Guid.Empty,
                    OrderIndex = i,
                    City = stop.City,
                    Address = stop.Address,
                    Coordinates = stop.Coordinates is null
                        ? null
                        : GeoPoint.Create(stop.Coordinates.Latitude, stop.Coordinates.Longitude),
                    EstimatedOffsetMinutes = reverseRoute ? null : stop.EstimatedOffsetMinutes,
                    PriceFromStart = reverseRoute ? null : stop.PriceFromStart
                });
            }
        }

        var paymentMethods = GetAcceptedPaymentMethods();
        if (Price > 0 && paymentMethods.Count == 0)
        {
            paymentMethods = [EPaymentMethod.Cash];
        }

        var clone = new TransportOffer
        {
            UserId = ownerUserId,
            StartLocationId = startLocationId,
            StartLocation = startLocation,
            DestinationLocationId = destinationLocationId,
            DestinationLocation = destinationLocation,
            VehicleId = vehicleId,
            Vehicle = vehicle,
            StopLocations = clonedStops,
            ScheduleId = null,
            AvailableSeatCount = AvailableSeatCount,
            Price = Price,
            IsAd = true,
            Description = Description,
            StartAt = DateTime.SpecifyKind(startAtUtc, DateTimeKind.Utc),
            LuggageSize = LuggageSize,
            PetsAllowed = PetsAllowed,
            SmokingAllowed = SmokingAllowed,
            FlexiblePickup = FlexiblePickup
        };
        clone.ConfigureInstantBook(GetInstantBookPolicy());
        clone.ConfigurePayment(Price, paymentMethods, PaymentInstructions);
        return clone;
    }
}
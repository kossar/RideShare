using Microsoft.EntityFrameworkCore;
using RideShare.Application.DTOs.Identity;
using RideShare.Application.Helpers;
using RideShare.Application.Interfaces;
using RideShare.Domain.Identity;
using RideShare.Infrastructure.Persistence;

namespace RideShare.Infrastructure.Repositories;

public sealed class AccountDataExportRepository : IAccountDataExportRepository
{
    private const int MaxExportItems = 1000;
    private readonly AppDbContext _dbContext;
    private readonly IFileStorageService? _fileStorageService;

    public AccountDataExportRepository(
        AppDbContext dbContext,
        IFileStorageService? fileStorageService = null)
    {
        _dbContext = dbContext;
        _fileStorageService = fileStorageService;
    }

    public async Task<AccountDataExportModel?> GetUserDataExportAsync(
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        var profileRow = await _dbContext.Users
            .AsNoTracking()
            .Where(u => u.Id == userId && !u.IsDeleted)
            .Select(u => new
            {
                u.Id,
                u.FirstName,
                u.LastName,
                Email = u.Email ?? string.Empty,
                u.PhoneNumber,
                u.AvatarUrl,
                u.Bio,
                u.Chattiness,
                u.MusicPreference,
                u.SpokenLanguages,
                u.EmailConfirmed,
                u.CreatedAt,
                u.ModifiedAt
            })
            .FirstOrDefaultAsync(cancellationToken);

        if (profileRow == null)
        {
            return null;
        }

        var profile = new ExportedProfileModel
        {
            Id = profileRow.Id,
            FirstName = profileRow.FirstName,
            LastName = profileRow.LastName,
            Email = profileRow.Email,
            PhoneNumber = profileRow.PhoneNumber,
            AvatarUrl = _fileStorageService != null
                ? _fileStorageService.ResolvePublicUrl(profileRow.AvatarUrl)
                : profileRow.AvatarUrl,
            Bio = profileRow.Bio,
            Chattiness = TravelerProfileRules.FormatChattiness(profileRow.Chattiness),
            MusicPreference = TravelerProfileRules.FormatMusicPreference(profileRow.MusicPreference),
            SpokenLanguages = TravelerProfileRules.ParseSpokenLanguages(profileRow.SpokenLanguages),
            EmailConfirmed = profileRow.EmailConfirmed,
            CreatedAt = profileRow.CreatedAt,
            ModifiedAt = profileRow.ModifiedAt
        };

        var vehicles = await _dbContext.Vehicle
            .AsNoTracking()
            .Where(v => !v.IsDeleted && !v.IsSnapshot && v.UserId == userId)
            .OrderByDescending(v => v.CreatedAt)
            .ThenByDescending(v => v.Id)
            .Take(MaxExportItems)
            .Select(v => new ExportedVehicleModel
            {
                Id = v.Id,
                Make = v.Make,
                Model = v.Model,
                Color = v.Color,
                DefaultSeatCount = v.DefaultSeatCount,
                Number = v.Number,
                CreatedAt = v.CreatedAt,
                ModifiedAt = v.ModifiedAt
            })
            .ToListAsync(cancellationToken);

        var locations = await _dbContext.Location
            .AsNoTracking()
            .Where(l => !l.IsDeleted && !l.IsSnapshot && l.UserId == userId)
            .OrderByDescending(l => l.CreatedAt)
            .ThenByDescending(l => l.Id)
            .Take(MaxExportItems)
            .Select(l => new ExportedLocationModel
            {
                Id = l.Id,
                Country = l.Country,
                Province = l.Province,
                City = l.City,
                Address = l.Address,
                Description = l.Description,
                Latitude = l.Coordinates != null ? (double?)l.Coordinates.Latitude : null,
                Longitude = l.Coordinates != null ? (double?)l.Coordinates.Longitude : null,
                CreatedAt = l.CreatedAt,
                ModifiedAt = l.ModifiedAt
            })
            .ToListAsync(cancellationToken);

        var offers = await _dbContext.TransportOffer
            .AsNoTracking()
            .Where(o => !o.IsDeleted && o.UserId == userId && o.IsAd)
            .OrderByDescending(o => o.CreatedAt)
            .ThenByDescending(o => o.Id)
            .Take(MaxExportItems)
            .Select(o => new ExportedTransportOfferModel
            {
                Id = o.Id,
                OriginCity = o.StartLocation != null ? o.StartLocation.City : string.Empty,
                OriginAddress = o.StartLocation != null ? o.StartLocation.Address : string.Empty,
                DestinationCity = o.DestinationLocation != null ? o.DestinationLocation.City : string.Empty,
                DestinationAddress = o.DestinationLocation != null ? o.DestinationLocation.Address : string.Empty,
                VehicleId = o.VehicleId,
                AvailableSeatCount = o.AvailableSeatCount,
                Price = o.Price,
                AcceptedPaymentMethods = PaymentMethodHelper.ToMethodNames(o.AcceptsCash, o.AcceptsBankTransfer),
                PaymentInstructions = o.PaymentInstructions,
                Description = o.Description,
                StartAt = o.StartAt,
                LuggageSize = o.LuggageSize != null ? o.LuggageSize.Value.ToString() : null,
                PetsAllowed = o.PetsAllowed,
                SmokingAllowed = o.SmokingAllowed,
                FlexiblePickup = o.FlexiblePickup,
                InstantBookEnabled = o.InstantBookEnabled,
                InstantBookVerifiedOnly = o.InstantBookVerifiedOnly,
                InstantBookMinRating = o.InstantBookMinRating,
                CreatedAt = o.CreatedAt,
                ModifiedAt = o.ModifiedAt
            })
            .ToListAsync(cancellationToken);

        var needs = await _dbContext.TransportNeed
            .AsNoTracking()
            .Where(n => !n.IsDeleted && n.UserId == userId && n.IsAd)
            .OrderByDescending(n => n.CreatedAt)
            .ThenByDescending(n => n.Id)
            .Take(MaxExportItems)
            .Select(n => new ExportedTransportNeedModel
            {
                Id = n.Id,
                OriginCity = n.StartLocation != null ? n.StartLocation.City : string.Empty,
                OriginAddress = n.StartLocation != null ? n.StartLocation.Address : string.Empty,
                DestinationCity = n.DestinationLocation != null ? n.DestinationLocation.City : string.Empty,
                DestinationAddress = n.DestinationLocation != null ? n.DestinationLocation.Address : string.Empty,
                PersonCount = n.PersonCount,
                Price = n.Price,
                Description = n.Description,
                StartAt = n.StartAt,
                LuggageSize = n.LuggageSize != null ? n.LuggageSize.Value.ToString() : null,
                PetsAllowed = n.PetsAllowed,
                SmokingAllowed = n.SmokingAllowed,
                FlexiblePickup = n.FlexiblePickup,
                CreatedAt = n.CreatedAt,
                ModifiedAt = n.ModifiedAt
            })
            .ToListAsync(cancellationToken);

        var bookings = await _dbContext.Transports
            .AsNoTracking()
            .Where(t => !t.IsDeleted
                        && t.TransportNeed != null
                        && t.TransportOffer != null
                        && (t.UserId == userId || t.TransportNeed.UserId == userId || t.TransportOffer.UserId == userId))
            .OrderByDescending(t => t.CreatedAt)
            .ThenByDescending(t => t.Id)
            .Take(MaxExportItems)
            .Select(t => new ExportedBookingModel
            {
                Id = t.Id,
                Role = t.TransportNeed!.UserId == userId ? "Passenger" : "Driver",
                Status = t.Status.ToString(),
                TargetAdType = t.TransportNeed.IsAd ? "Need" : "Offer",
                TargetAdId = t.TransportNeed.IsAd ? t.TransportNeedId : t.TransportOfferId,
                SubmittedByYou = t.UserId == userId,
                OriginCity = t.TransportNeed.IsAd
                    ? (t.TransportNeed.StartLocation != null ? t.TransportNeed.StartLocation.City : string.Empty)
                    : (t.TransportOffer!.StartLocation != null ? t.TransportOffer.StartLocation.City : string.Empty),
                DestinationCity = t.TransportNeed.IsAd
                    ? (t.TransportNeed.DestinationLocation != null ? t.TransportNeed.DestinationLocation.City : string.Empty)
                    : (t.TransportOffer!.DestinationLocation != null ? t.TransportOffer.DestinationLocation.City : string.Empty),
                StartAt = t.TransportOffer!.IsAd ? t.TransportOffer.StartAt : t.TransportNeed.StartAt,
                Price = t.TransportNeed.IsAd ? t.TransportOffer!.Price : t.TransportNeed.Price,
                SeatCount = t.TransportNeed.PersonCount,
                CreatedAt = t.CreatedAt,
                ModifiedAt = t.ModifiedAt
            })
            .ToListAsync(cancellationToken);

        var reviews = await _dbContext.Reviews
            .AsNoTracking()
            .Where(r => !r.IsDeleted && (r.ReviewerId == userId || (r.RevieweeId == userId && r.IsPublished)))
            .OrderByDescending(r => r.CreatedAt)
            .ThenByDescending(r => r.Id)
            .Take(MaxExportItems)
            .Select(r => new ExportedReviewModel
            {
                Id = r.Id,
                TransportId = r.TransportId,
                Direction = r.ReviewerId == userId ? "Given" : "Received",
                Rating = r.Rating,
                Comment = r.Comment,
                CreatedAt = r.CreatedAt
            })
            .ToListAsync(cancellationToken);

        var notifications = await _dbContext.Notifications
            .AsNoTracking()
            .Where(n => !n.IsDeleted && n.UserId == userId)
            .OrderByDescending(n => n.CreatedAt)
            .ThenByDescending(n => n.Id)
            .Take(MaxExportItems)
            .Select(n => new ExportedNotificationModel
            {
                Id = n.Id,
                Type = n.Type.ToString(),
                Title = n.Title,
                Body = n.Body,
                LinkUrl = n.LinkUrl,
                RelatedTransportId = n.RelatedTransportId,
                IsRead = n.ReadAt != null,
                ReadAt = n.ReadAt,
                CreatedAt = n.CreatedAt
            })
            .ToListAsync(cancellationToken);

        return new AccountDataExportModel
        {
            ExportedAt = DateTime.UtcNow,
            Profile = profile,
            Vehicles = vehicles,
            Locations = locations,
            Ads = new ExportedAdsModel
            {
                Offers = offers,
                Needs = needs
            },
            Bookings = bookings,
            Reviews = reviews,
            Notifications = notifications
        };
    }
}
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using RideShare.Domain.Common;
using RideShare.Domain.Entities;
using RideShare.Domain.Enums;
using RideShare.Domain.Identity;

namespace RideShare.Infrastructure.Persistence;

public class AppDbContext : IdentityDbContext<
    User,
    Role,
    Guid,
    IdentityUserClaim<Guid>,
    UserRole,
    IdentityUserLogin<Guid>,
    IdentityRoleClaim<Guid>,
    IdentityUserToken<Guid>>
{
    public DbSet<Transport> Transports { get; set; } = default!;
    public DbSet<TransportNeed> TransportNeed { get; set; } = default!;
    public DbSet<TransportOffer> TransportOffer { get; set; } = default!;
    public DbSet<TransportOfferStop> TransportOfferStops { get; set; } = default!;
    public DbSet<OfferWaitlistEntry> OfferWaitlistEntries { get; set; } = default!;
    public DbSet<Location> Location { get; set; } = default!;
    public DbSet<Vehicle> Vehicle { get; set; } = default!;
    public DbSet<Schedule> Schedule { get; set; } = default!;
    public DbSet<QuestionAnswer> QuestionAnswer { get; set; } = default!;
    public DbSet<ChatMessage> ChatMessages { get; set; } = default!;
    public DbSet<Notification> Notifications { get; set; } = default!;
    public DbSet<Review> Reviews { get; set; } = default!;
    public DbSet<Report> Reports { get; set; } = default!;
    public DbSet<SavedAlert> SavedAlerts { get; set; } = default!;
    public DbSet<UserBlock> UserBlocks { get; set; } = default!;
    public DbSet<RefreshToken> RefreshTokens { get; set; } = default!;
    public DbSet<UserNotificationPreference> UserNotificationPreferences { get; set; } = default!;
    public DbSet<DepartureReminderLog> DepartureReminderLogs { get; set; } = default!;
    public DbSet<TripShare> TripShares { get; set; } = default!;
    public DbSet<UserDevice> UserDevices { get; set; } = default!;
    public DbSet<IdempotencyRecord> IdempotencyRecords { get; set; } = default!;

    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options)
    {
    }

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        builder.Entity<IdentityUserClaim<Guid>>().ToTable("UserClaim");
        builder.Entity<IdentityUserLogin<Guid>>().ToTable("UserLogin");
        builder.Entity<IdentityRoleClaim<Guid>>().ToTable("RoleClaim");
        builder.Entity<IdentityUserToken<Guid>>().ToTable("UserToken");
        builder.Entity<Role>().ToTable("Role");
        builder.Entity<User>().ToTable("User");
        builder.Entity<UserRole>().ToTable("UserRole");

        foreach (var relationship in builder.Model.GetEntityTypes().SelectMany(e => e.GetForeignKeys()))
        {
            relationship.DeleteBehavior = DeleteBehavior.Restrict;
        }

        builder.Entity<UserRole>()
            .HasOne(x => x.User)
            .WithMany(x => x!.UserRoles)
            .HasForeignKey(x => x.UserId);

        builder.Entity<UserRole>()
            .HasOne(x => x.Role)
            .WithMany(x => x!.UserRoles)
            .HasForeignKey(x => x.RoleId);

        builder.Entity<User>().Property(u => u.FirstName).HasMaxLength(128);
        builder.Entity<User>().Property(u => u.LastName).HasMaxLength(128);
        builder.Entity<User>().Property(u => u.Email).HasMaxLength(128);
        builder.Entity<User>().Property(u => u.PhoneNumber).HasMaxLength(64);
        builder.Entity<User>().Property(u => u.PreferredLocale).HasMaxLength(16);
        builder.Entity<User>().Property(u => u.AvatarUrl).HasMaxLength(512);
        builder.Entity<User>().Property(u => u.Bio).HasMaxLength(TravelerProfileRules.MaxBioLength);
        builder.Entity<User>().Property(u => u.SpokenLanguages).HasMaxLength(TravelerProfileRules.MaxSpokenLanguagesColumnLength);
        builder.Entity<User>().Property(u => u.DepartureReminderMinutes).HasMaxLength(128);
        builder.Entity<Role>().Property(r => r.DisplayName).HasMaxLength(64);

        // Transport
        builder.Entity<Transport>().Property(t => t.CancellationReason).HasMaxLength(300);
        builder.Entity<Transport>().Property(t => t.NoShowReason).HasMaxLength(300);
        builder.Entity<Transport>().Property(t => t.DriverCheckInStatus).HasDefaultValue(ECheckInStatus.None);
        builder.Entity<Transport>().Property(t => t.PassengerCheckInStatus).HasDefaultValue(ECheckInStatus.None);

        builder.Entity<Transport>()
            .HasOne(t => t.TransportNeed)
            .WithMany(n => n.Transports)
            .HasForeignKey(t => t.TransportNeedId);

        builder.Entity<Transport>()
            .HasOne(t => t.TransportOffer)
            .WithMany(o => o.Transports)
            .HasForeignKey(t => t.TransportOfferId);

        builder.Entity<Transport>()
            .HasOne(t => t.PickupStop)
            .WithMany()
            .HasForeignKey(t => t.PickupStopId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.Entity<Transport>()
            .HasOne(t => t.DropoffStop)
            .WithMany()
            .HasForeignKey(t => t.DropoffStopId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.Entity<Transport>()
            .HasIndex(t => t.PickupStopId, "IX_Transports_PickupStopId")
            .HasFilter("\"PickupStopId\" IS NOT NULL");

        builder.Entity<Transport>()
            .HasIndex(t => t.DropoffStopId, "IX_Transports_DropoffStopId")
            .HasFilter("\"DropoffStopId\" IS NOT NULL");

        builder.Entity<Transport>()
            .HasIndex(t => t.TransportNeedId, "IX_Transports_TransportNeedId");

        builder.Entity<Transport>()
            .HasIndex(t => t.TransportOfferId, "IX_Transports_TransportOfferId");

        builder.Entity<Transport>()
            .HasIndex(t => new { t.TransportNeedId, t.UserId }, "IX_Transports_Active_Need_User")
            .IsUnique()
            .HasFilter("\"IsDeleted\" = false AND \"Status\" IN (10, 20)");

        builder.Entity<Transport>()
            .HasIndex(t => new { t.TransportOfferId, t.TransportNeedId, t.UserId }, "IX_Transports_Active_Offer_User")
            .IsUnique()
            .HasFilter("\"IsDeleted\" = false AND \"Status\" IN (10, 20)");

        builder.Entity<Transport>()
            .HasIndex(t => t.TransportNeedId, "IX_Transports_Accepted_Need")
            .IsUnique()
            .HasFilter("\"IsDeleted\" = false AND \"Status\" = 20");

        builder.Entity<Transport>()
            .HasIndex(t => new { t.TransportNeedId, t.IsDeleted, t.Status }, "IX_Transports_Need_IsDeleted_Status");

        builder.Entity<Transport>()
            .HasIndex(t => new { t.TransportOfferId, t.IsDeleted, t.Status }, "IX_Transports_Offer_IsDeleted_Status");

        builder.Entity<Transport>()
            .HasIndex(t => new { t.IsDeleted, t.Status }, "IX_Transports_IsDeleted_Status");

        builder.Entity<Transport>()
            .HasIndex(t => t.NoShowReportedByUserId, "IX_Transports_NoShowReportedByUserId")
            .HasFilter("\"IsDeleted\" = false AND \"Status\" = 60");

        builder.Entity<Transport>()
            .HasIndex(
                t => new { t.IsDeleted, t.Status, t.ReviewRemindersProcessedAt, t.ReviewRemindersClaimedUntilUtc },
                "IX_Transports_PendingReviewReminders")
            .HasFilter("\"IsDeleted\" = false AND \"Status\" = 40 AND \"ReviewRemindersProcessedAt\" IS NULL");

        builder.Entity<Transport>()
            .HasIndex(t => new { t.CancelledByUserId, t.IsDeleted, t.Status, t.CancelledAt }, "IX_Transports_CancelledByUserId_Status_CancelledAt")
            .HasFilter("\"IsDeleted\" = false AND \"Status\" = 50 AND \"CancelledByUserId\" IS NOT NULL");

        builder.Entity<Transport>()
            .HasIndex(t => new { t.IsDeleted, t.RespondedAt }, "IX_Transports_IsDeleted_RespondedAt")
            .HasFilter("\"IsDeleted\" = false AND \"RespondedAt\" IS NOT NULL");

        // TransportNeed
        builder.Entity<TransportNeed>()
            .HasOne(t => t.StartLocation)
            .WithMany(l => l.TransportNeedStartLocations)
            .HasForeignKey(t => t.StartLocationId);

        builder.Entity<TransportNeed>()
            .HasOne(t => t.DestinationLocation)
            .WithMany(l => l.TransportNeedDestinationLocations)
            .HasForeignKey(t => t.DestinationLocationId);

        builder.Entity<TransportNeed>()
            .HasOne(t => t.Schedule)
            .WithMany(s => s.TransportNeeds)
            .HasForeignKey(t => t.ScheduleId);

        builder.Entity<TransportNeed>().Property(n => n.Price).HasPrecision(9, 2);
        builder.Entity<TransportNeed>().Property(n => n.Description).HasMaxLength(512);
        builder.Entity<TransportNeed>().HasIndex(n => new { n.IsDeleted, n.IsAd, n.StartAt, n.CreatedAt });
        builder.Entity<TransportNeed>().HasIndex(n => new
        {
            n.IsDeleted,
            n.IsAd,
            n.LuggageSize,
            n.PetsAllowed,
            n.SmokingAllowed,
            n.FlexiblePickup,
            n.StartAt
        });
        builder.Entity<TransportNeed>().HasIndex(n => new { n.UserId, n.IsDeleted });

        // TransportOffer
        builder.Entity<TransportOffer>()
            .HasOne(t => t.StartLocation)
            .WithMany(l => l.TransportOfferStartLocations)
            .HasForeignKey(t => t.StartLocationId);

        builder.Entity<TransportOffer>()
            .HasOne(t => t.DestinationLocation)
            .WithMany(l => l.TransportOfferDestinationLocations)
            .HasForeignKey(t => t.DestinationLocationId);

        builder.Entity<TransportOffer>()
            .HasOne(t => t.Vehicle)
            .WithMany(v => v.TransportOffers)
            .HasForeignKey(t => t.VehicleId);

        builder.Entity<TransportOffer>()
            .HasOne(t => t.Schedule)
            .WithMany(s => s.TransportOffers)
            .HasForeignKey(t => t.ScheduleId);

        builder.Entity<TransportOffer>().Property(o => o.Price).HasPrecision(9, 2);
        builder.Entity<TransportOffer>().Property(o => o.PaymentInstructions).HasMaxLength(Domain.Entities.TransportOffer.MaxPaymentInstructionsLength);
        builder.Entity<TransportOffer>().Property(o => o.Description).HasMaxLength(512);
        builder.Entity<TransportOffer>().Property(o => o.InstantBookMinRating).HasPrecision(3, 2);
        builder.Entity<TransportOffer>().HasIndex(o => new { o.IsDeleted, o.IsAd, o.StartAt, o.CreatedAt });
        builder.Entity<TransportOffer>().HasIndex(o => new { o.IsDeleted, o.IsAd, o.InstantBookEnabled, o.StartAt, o.CreatedAt });
        builder.Entity<TransportOffer>().HasIndex(o => new { o.IsDeleted, o.IsAd, o.AcceptsCash, o.AcceptsBankTransfer, o.StartAt });
        builder.Entity<TransportOffer>().HasIndex(o => new
        {
            o.IsDeleted,
            o.IsAd,
            o.LuggageSize,
            o.PetsAllowed,
            o.SmokingAllowed,
            o.FlexiblePickup,
            o.StartAt
        });
        builder.Entity<TransportOffer>().HasIndex(o => new { o.UserId, o.IsDeleted });
        builder.Entity<TransportOffer>()
            .HasIndex(o => o.LiveLocationExpiresAtUtc, "IX_TransportOffer_LiveLocationExpiresAtUtc")
            .HasFilter("\"LiveLocationExpiresAtUtc\" IS NOT NULL");

        // TransportOfferStop
        builder.Entity<TransportOfferStop>()
            .HasOne(s => s.TransportOffer)
            .WithMany(o => o.StopLocations)
            .HasForeignKey(s => s.TransportOfferId);

        builder.Entity<TransportOfferStop>().Property(s => s.City).HasMaxLength(128).IsRequired();
        builder.Entity<TransportOfferStop>().Property(s => s.Address).HasMaxLength(256);
        builder.Entity<TransportOfferStop>().Property(s => s.PriceFromStart).HasPrecision(9, 2);
        builder.Entity<TransportOfferStop>().HasIndex(
            s => new { s.TransportOfferId, s.IsDeleted, s.OrderIndex },
            "IX_TransportOfferStops_Offer_IsDeleted_OrderIndex");
        builder.Entity<TransportOfferStop>().OwnsOne(s => s.Coordinates, nav =>
        {
            nav.Property(c => c.Latitude).HasColumnName("Latitude");
            nav.Property(c => c.Longitude).HasColumnName("Longitude");
            nav.HasIndex(c => new { c.Latitude, c.Longitude }, "IX_TransportOfferStops_Coordinates")
                .HasFilter("\"Latitude\" IS NOT NULL AND \"Longitude\" IS NOT NULL");
        });

        // OfferWaitlistEntry
        builder.Entity<OfferWaitlistEntry>()
            .HasOne(w => w.TransportOffer)
            .WithMany(o => o.WaitlistEntries)
            .HasForeignKey(w => w.TransportOfferId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.Entity<OfferWaitlistEntry>()
            .HasOne(w => w.User)
            .WithMany()
            .HasForeignKey(w => w.UserId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.Entity<OfferWaitlistEntry>()
            .HasOne(w => w.PickupStop)
            .WithMany()
            .HasForeignKey(w => w.PickupStopId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.Entity<OfferWaitlistEntry>()
            .HasOne(w => w.DropoffStop)
            .WithMany()
            .HasForeignKey(w => w.DropoffStopId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.Entity<OfferWaitlistEntry>()
            .HasIndex(w => w.PickupStopId, "IX_OfferWaitlistEntries_PickupStopId")
            .HasFilter("\"PickupStopId\" IS NOT NULL");

        builder.Entity<OfferWaitlistEntry>()
            .HasIndex(w => w.DropoffStopId, "IX_OfferWaitlistEntries_DropoffStopId")
            .HasFilter("\"DropoffStopId\" IS NOT NULL");

        builder.Entity<OfferWaitlistEntry>()
            .HasIndex(
                w => new { w.TransportOfferId, w.UserId },
                "IX_OfferWaitlistEntries_Active_Offer_User")
            .IsUnique()
            .HasFilter("\"IsDeleted\" = false AND \"NotifiedAt\" IS NULL");

        builder.Entity<OfferWaitlistEntry>()
            .HasIndex(
                w => new { w.TransportOfferId, w.IsDeleted, w.NotifiedAt, w.RequestedSeats },
                "IX_OfferWaitlistEntries_Offer_Active_Seats");

        builder.Entity<OfferWaitlistEntry>()
            .HasIndex(
                w => new { w.UserId, w.IsDeleted, w.NotifiedAt },
                "IX_OfferWaitlistEntries_User_Active");

        // Schedule
        builder.Entity<Schedule>().Property(s => s.Name).HasMaxLength(128);

        // Vehicle
        builder.Entity<Vehicle>()
            .HasOne(v => v.User)
            .WithMany(u => u.Vehicles)
            .HasForeignKey(v => v.UserId);

        builder.Entity<Vehicle>().Property(v => v.Make).HasMaxLength(128);
        builder.Entity<Vehicle>().Property(v => v.Model).HasMaxLength(128);
        builder.Entity<Vehicle>().Property(v => v.Color).HasMaxLength(64);
        builder.Entity<Vehicle>().Property(v => v.Number).HasMaxLength(32);
        builder.Entity<Vehicle>().HasIndex(v => new { v.UserId, v.IsDeleted, v.CreatedAt });
        builder.Entity<Vehicle>().HasIndex(
            v => new { v.UserId, v.IsDeleted, v.IsSnapshot, v.CreatedAt },
            "IX_Vehicle_UserId_IsDeleted_IsSnapshot_CreatedAt");

        // Location
        builder.Entity<Location>()
            .HasOne(l => l.User)
            .WithMany(u => u.Locations)
            .HasForeignKey(l => l.UserId);

        builder.Entity<Location>().Property(l => l.Country).HasMaxLength(128);
        builder.Entity<Location>().Property(l => l.Province).HasMaxLength(128);
        builder.Entity<Location>().Property(l => l.City).HasMaxLength(128);
        builder.Entity<Location>().Property(l => l.Address).HasMaxLength(256);
        builder.Entity<Location>().Property(l => l.Description).HasMaxLength(512);
        builder.Entity<Location>().HasIndex(l => new { l.UserId, l.IsDeleted, l.CreatedAt });
        builder.Entity<Location>().HasIndex(
            l => new { l.UserId, l.IsDeleted, l.IsSnapshot, l.CreatedAt },
            "IX_Location_UserId_IsDeleted_IsSnapshot_CreatedAt");
        builder.Entity<Location>().OwnsOne(l => l.Coordinates, nav =>
        {
            nav.Property(c => c.Latitude).HasColumnName("Latitude");
            nav.Property(c => c.Longitude).HasColumnName("Longitude");
            nav.HasIndex(c => new { c.Latitude, c.Longitude }, "IX_Location_Coordinates")
                .HasFilter("\"Latitude\" IS NOT NULL AND \"Longitude\" IS NOT NULL");
        });

        // QuestionAnswer
        builder.Entity<QuestionAnswer>()
            .HasOne(q => q.User)
            .WithMany(u => u.QuestionAnswers)
            .HasForeignKey(q => q.UserId);

        builder.Entity<QuestionAnswer>().Property(q => q.Question).HasMaxLength(512);
        builder.Entity<QuestionAnswer>().Property(q => q.Answer).HasMaxLength(2048);
        builder.Entity<QuestionAnswer>()
            .HasIndex(q => new { q.IsDeleted, q.CreatedAt }, "IX_QuestionAnswer_IsDeleted_CreatedAt");

        // ChatMessage
        builder.Entity<ChatMessage>()
            .HasOne(m => m.Transport)
            .WithMany(t => t.ChatMessages)
            .HasForeignKey(m => m.TransportId);

        builder.Entity<ChatMessage>()
            .HasOne(m => m.Sender)
            .WithMany()
            .HasForeignKey(m => m.SenderId);

        builder.Entity<ChatMessage>().Property(m => m.Content).HasMaxLength(1000).IsRequired();
        builder.Entity<ChatMessage>().HasIndex(m => new { m.TransportId, m.IsDeleted, m.CreatedAt });
        builder.Entity<ChatMessage>().HasIndex(m => new { m.TransportId, m.IsDeleted, m.SenderId, m.ReadAt });

        // Notification
        builder.Entity<Notification>()
            .HasOne(n => n.User)
            .WithMany()
            .HasForeignKey(n => n.UserId);

        builder.Entity<Notification>().Property(n => n.Title).HasMaxLength(160).IsRequired();
        builder.Entity<Notification>().Property(n => n.Body).HasMaxLength(512).IsRequired();
        builder.Entity<Notification>().Property(n => n.TemplateKey).HasMaxLength(64);
        builder.Entity<Notification>().Property(n => n.TemplateParamsJson).HasMaxLength(2048);
        builder.Entity<Notification>().Property(n => n.LinkUrl).HasMaxLength(256);
        builder.Entity<Notification>().HasIndex(n => new { n.UserId, n.IsDeleted, n.ReadAt, n.CreatedAt });
        builder.Entity<Notification>()
            .HasIndex(
                n => new { n.UserId, n.RelatedTransportId, n.Type },
                "IX_Notifications_Unique_ReviewReminder")
            .IsUnique()
            .HasFilter("\"IsDeleted\" = false AND \"RelatedTransportId\" IS NOT NULL AND \"Type\" = 7");

        // Review
        builder.Entity<Review>()
            .HasOne(r => r.Reviewer)
            .WithMany()
            .HasForeignKey(r => r.ReviewerId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.Entity<Review>()
            .HasOne(r => r.Reviewee)
            .WithMany(u => u.ReviewsReceived)
            .HasForeignKey(r => r.RevieweeId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.Entity<Review>()
            .HasOne(r => r.Transport)
            .WithMany(t => t.Reviews)
            .HasForeignKey(r => r.TransportId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.Entity<Review>().Property(r => r.Comment).HasMaxLength(500);
        builder.Entity<Review>().Property(r => r.IsPublished).HasDefaultValue(false);
        builder.Entity<Review>().Property(r => r.IsModerated).HasDefaultValue(false);
        builder.Entity<Review>()
            .HasIndex(r => new { r.ReviewerId, r.TransportId })
            .IsUnique()
            .HasFilter("\"IsDeleted\" = false OR \"IsModerated\" = true");
        builder.Entity<Review>().HasIndex(r => new { r.RevieweeId, r.IsDeleted, r.IsPublished, r.CreatedAt });
        builder.Entity<Review>().HasIndex(
            r => new { r.IsDeleted, r.IsPublished, r.TransportId },
            "IX_Reviews_IsDeleted_IsPublished_TransportId");

        // Report
        builder.Entity<Report>()
            .HasOne(r => r.Reporter)
            .WithMany()
            .HasForeignKey(r => r.ReporterId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.Entity<Report>()
            .HasOne(r => r.TargetUser)
            .WithMany()
            .HasForeignKey(r => r.TargetUserId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.Entity<Report>()
            .HasOne(r => r.Transport)
            .WithMany(t => t.Reports)
            .HasForeignKey(r => r.TransportId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.Entity<Report>()
            .HasOne(r => r.TargetReview)
            .WithMany()
            .HasForeignKey(r => r.TargetReviewId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.Entity<Report>().Property(r => r.Reason).HasMaxLength(1000).IsRequired();
        builder.Entity<Report>().Property(r => r.DisputeReason).HasMaxLength(500);
        builder.Entity<Report>().Property(r => r.TargetAdType).HasConversion<string>().HasMaxLength(16);
        builder.Entity<Report>().Property(r => r.ResolutionNote).HasMaxLength(500);
        builder.Entity<Report>().HasIndex(r => new { r.IsDeleted, r.Status, r.CreatedAt });
        builder.Entity<Report>().HasIndex(r => new { r.IsDeleted, r.Status, r.Category, r.CreatedAt });
        builder.Entity<Report>()
            .HasIndex(r => new { r.TransportId, r.IsDeleted, r.Category, r.Status }, "IX_Reports_Transport_Category_Status")
            .HasFilter("\"TransportId\" IS NOT NULL");
        builder.Entity<Report>()
            .HasIndex(r => r.TargetReviewId, "IX_Reports_TargetReviewId")
            .HasFilter("\"TargetReviewId\" IS NOT NULL");

        // SavedAlert
        builder.Entity<SavedAlert>()
            .HasOne(a => a.User)
            .WithMany(u => u.SavedAlerts)
            .HasForeignKey(a => a.UserId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.Entity<SavedAlert>().Property(a => a.OriginCity).HasMaxLength(128);
        builder.Entity<SavedAlert>().Property(a => a.DestinationCity).HasMaxLength(128);
        builder.Entity<SavedAlert>().Property(a => a.MaxPrice).HasPrecision(9, 2);
        builder.Entity<SavedAlert>().HasIndex(a => new { a.UserId, a.IsDeleted, a.CreatedAt });
        builder.Entity<SavedAlert>().HasIndex(a => new { a.IsDeleted, a.IsActive, a.AdType });
        builder.Entity<SavedAlert>().HasIndex(a => new
        {
            a.IsDeleted,
            a.IsActive,
            a.AdType,
            a.LuggageSize,
            a.PetsAllowed,
            a.SmokingAllowed,
            a.FlexiblePickup
        });

        // UserBlock
        builder.Entity<UserBlock>()
            .HasOne(b => b.Blocker)
            .WithMany()
            .HasForeignKey(b => b.BlockerId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.Entity<UserBlock>()
            .HasOne(b => b.BlockedUser)
            .WithMany()
            .HasForeignKey(b => b.BlockedUserId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.Entity<UserBlock>()
            .HasIndex(b => new { b.BlockerId, b.BlockedUserId }, "IX_UserBlocks_Active_Blocker_Blocked")
            .IsUnique()
            .HasFilter("\"IsDeleted\" = false");

        builder.Entity<UserBlock>()
            .HasIndex(b => new { b.BlockerId, b.IsDeleted, b.CreatedAt }, "IX_UserBlocks_Blocker_IsDeleted_CreatedAt");

        builder.Entity<UserBlock>()
            .HasIndex(b => new { b.BlockedUserId, b.BlockerId, b.IsDeleted }, "IX_UserBlocks_Blocked_Blocker_IsDeleted");

        // RefreshToken
        builder.Entity<RefreshToken>()
            .HasOne(t => t.User)
            .WithMany(u => u.RefreshTokens)
            .HasForeignKey(t => t.UserId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.Entity<RefreshToken>().Property(t => t.TokenHash).HasMaxLength(64).IsRequired();
        builder.Entity<RefreshToken>().Property(t => t.ReplacedByTokenHash).HasMaxLength(64);
        builder.Entity<RefreshToken>().Property(t => t.DeviceName).HasMaxLength(256);

        builder.Entity<RefreshToken>()
            .HasIndex(t => t.TokenHash, "IX_RefreshTokens_TokenHash")
            .IsUnique();

        builder.Entity<RefreshToken>()
            .HasIndex(t => new { t.UserId, t.IsDeleted, t.RevokedAt, t.ExpiresAt, t.CreatedAt }, "IX_RefreshTokens_User_Active");

        builder.Entity<RefreshToken>()
            .HasIndex(t => new { t.FamilyId, t.UserId, t.RevokedAt }, "IX_RefreshTokens_Family_User_Revoked");

        // UserNotificationPreference
        builder.Entity<UserNotificationPreference>()
            .HasOne(p => p.User)
            .WithMany(u => u.NotificationPreferences)
            .HasForeignKey(p => p.UserId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.Entity<UserNotificationPreference>()
            .HasIndex(p => new { p.UserId, p.NotificationType }, "IX_UserNotificationPreferences_Active_User_Type")
            .IsUnique()
            .HasFilter("\"IsDeleted\" = false");

        // DepartureReminderLog
        builder.Entity<DepartureReminderLog>()
            .HasOne(l => l.Transport)
            .WithMany(t => t.DepartureReminderLogs)
            .HasForeignKey(l => l.TransportId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.Entity<DepartureReminderLog>()
            .HasOne(l => l.User)
            .WithMany()
            .HasForeignKey(l => l.UserId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.Entity<DepartureReminderLog>()
            .HasIndex(
                l => new { l.TransportId, l.UserId, l.LeadMinutes, l.ScheduledDepartureAtUtc },
                "IX_DepartureReminderLogs_Unique_Dispatch")
            .IsUnique()
            .HasFilter("\"IsDeleted\" = false");

        builder.Entity<DepartureReminderLog>()
            .HasIndex(l => new { l.TransportId, l.IsDeleted }, "IX_DepartureReminderLogs_Transport_IsDeleted");

        // TripShare
        builder.Entity<TripShare>()
            .HasOne(s => s.Transport)
            .WithMany(t => t.TripShares)
            .HasForeignKey(s => s.TransportId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.Entity<TripShare>()
            .HasOne(s => s.CreatedByUser)
            .WithMany()
            .HasForeignKey(s => s.CreatedByUserId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.Entity<TripShare>().Property(s => s.Token).HasMaxLength(64).IsRequired();

        builder.Entity<TripShare>()
            .HasIndex(s => s.Token, "IX_TripShares_Token")
            .IsUnique();

        builder.Entity<TripShare>()
            .HasIndex(
                s => new { s.TransportId, s.CreatedByUserId },
                "IX_TripShares_Transport_User_Active")
            .IsUnique()
            .HasFilter("\"IsDeleted\" = false AND \"RevokedAtUtc\" IS NULL");

        builder.Entity<TripShare>()
            .HasIndex(
                s => new { s.CreatedByUserId, s.IsDeleted, s.RevokedAtUtc },
                "IX_TripShares_User_Active");

        // UserDevice
        builder.Entity<UserDevice>()
            .HasOne(d => d.User)
            .WithMany(u => u.Devices)
            .HasForeignKey(d => d.UserId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.Entity<UserDevice>().Property(d => d.PushToken).HasMaxLength(512).IsRequired();
        builder.Entity<UserDevice>().Property(d => d.DeviceName).HasMaxLength(256);
        builder.Entity<UserDevice>().Property(d => d.Locale).HasMaxLength(16);

        builder.Entity<UserDevice>()
            .HasIndex(d => d.PushToken, "IX_UserDevices_Active_PushToken")
            .IsUnique()
            .HasFilter("\"IsDeleted\" = false");

        builder.Entity<UserDevice>()
            .HasIndex(d => new { d.UserId, d.IsDeleted, d.LastSeenAt }, "IX_UserDevices_User_IsDeleted_LastSeenAt");

        builder.Entity<UserDevice>()
            .HasIndex(d => new { d.UserId, d.SessionFamilyId, d.IsDeleted }, "IX_UserDevices_User_SessionFamily_IsDeleted");

        // IdempotencyRecord
        builder.Entity<IdempotencyRecord>()
            .HasOne<User>()
            .WithMany()
            .HasForeignKey(r => r.UserId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.Entity<IdempotencyRecord>().Property(r => r.RequestMethod).HasMaxLength(16).IsRequired();
        builder.Entity<IdempotencyRecord>().Property(r => r.RequestPath).HasMaxLength(256).IsRequired();
        builder.Entity<IdempotencyRecord>().Property(r => r.IdempotencyKey).HasMaxLength(128).IsRequired();
        builder.Entity<IdempotencyRecord>().Property(r => r.RequestHash).HasMaxLength(64).IsRequired();
        builder.Entity<IdempotencyRecord>().Property(r => r.ResponseContentType).HasMaxLength(128);
        builder.Entity<IdempotencyRecord>().Property(r => r.LocationHeader).HasMaxLength(512);

        builder.Entity<IdempotencyRecord>()
            .HasIndex(
                r => new { r.UserId, r.RequestMethod, r.RequestPath, r.IdempotencyKey },
                "IX_IdempotencyRecords_User_Method_Path_Key")
            .IsUnique();

        builder.Entity<IdempotencyRecord>()
            .HasIndex(r => r.ExpiresAtUtc, "IX_IdempotencyRecords_ExpiresAtUtc");
    }

    public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default) =>
        SaveChangesAsync(acceptAllChangesOnSuccess: true, cancellationToken: cancellationToken);

    public override async Task<int> SaveChangesAsync(
        bool acceptAllChangesOnSuccess,
        CancellationToken cancellationToken = default)
    {
        foreach (var entry in ChangeTracker.Entries<DomainEntity>().ToList())
        {
            switch (entry.State)
            {
                case EntityState.Added:
                    entry.Entity.CreatedAt = DateTime.UtcNow;
                    break;
                case EntityState.Modified:
                    entry.Entity.ModifiedAt = DateTime.UtcNow;
                    break;
                case EntityState.Deleted:
                    entry.State = EntityState.Modified;
                    entry.Entity.SoftDelete(DateTime.UtcNow);
                    break;
            }
        }

        return await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }
}
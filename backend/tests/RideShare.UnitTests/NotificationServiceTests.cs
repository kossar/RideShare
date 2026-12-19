using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using RideShare.Application.Common;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Device;
using RideShare.Application.DTOs.Notification;
using RideShare.Application.DTOs.Transport;
using RideShare.Application.Interfaces;
using RideShare.Application.Services;
using RideShare.Domain.Entities;
using RideShare.Domain.Enums;
using Xunit;

namespace RideShare.UnitTests;

public class NotificationServiceTests
{
    [Fact]
    public async Task NotifyAsync_WhenSaveChangesThrows_DetachesAddedNotificationBeforeRethrowing()
    {
        var uow = new StubUnitOfWork { ThrowOnNextSave = true };
        var service = new NotificationService(
            uow,
            new StubEmailSender(),
            NullLogger<NotificationService>.Instance);

        var act = () => service.NotifyAsync(
            Guid.NewGuid(),
            ENotificationType.OfferReceived,
            "Offer",
            "Body");

        await act.Should().ThrowAsync<InvalidOperationException>();
        uow.NotificationRepo.Pending.Should().BeEmpty();
        uow.DetachedEntities.Should().ContainSingle().Which.Should().BeOfType<Notification>();
    }

    [Fact]
    public async Task NotifyManyAsync_WhenSaveChangesThrows_DetachesAllAddedNotificationsBeforeRethrowing()
    {
        var uow = new StubUnitOfWork { ThrowOnNextSave = true };
        var service = new NotificationService(
            uow,
            new StubEmailSender(),
            NullLogger<NotificationService>.Instance);

        var recipients = new[]
        {
            new NotificationRecipientPayload(Guid.NewGuid(), "a@test.ee", "A", "Title", "Body 1"),
            new NotificationRecipientPayload(Guid.NewGuid(), "b@test.ee", "B", "Title", "Body 2")
        };

        var act = () => service.NotifyManyAsync(ENotificationType.ReviewReminder, recipients);

        await act.Should().ThrowAsync<InvalidOperationException>();
        uow.NotificationRepo.Pending.Should().BeEmpty();
        uow.DetachedEntities.Should().HaveCount(2);
    }

    [Fact]
    public async Task NotifyAsync_WhenRealtimeNotifierThrows_StillCompletesAndSendsEmail()
    {
        var userId = Guid.NewGuid();
        var uow = new StubUnitOfWork();
        uow.NotificationRepo.Recipients[userId] = new NotificationRecipientInfo(userId, "user@test.ee", "Test User");
        var emailSender = new StubEmailSender();
        var service = new NotificationService(
            uow,
            emailSender,
            NullLogger<NotificationService>.Instance,
            new ThrowingRealtimeNotifier());

        await service.NotifyAsync(
            userId,
            ENotificationType.ChatMessageReceived,
            "New message",
            "Hello");

        uow.NotificationRepo.Persisted.Should().ContainSingle();
        emailSender.Sent.Should().ContainSingle(m => m.ToEmail == "user@test.ee");
    }

    [Fact]
    public async Task UpdatePreferencesAsync_DetachesEntitiesAndRecovers_WhenConcurrentInsertTriggersUniqueViolation()
    {
        var userId = Guid.NewGuid();
        var uow = new StubUnitOfWork();
        uow.BeforeSaveActions.Enqueue(() =>
        {
            uow.PreferenceRepo.Persisted.Add(new UserNotificationPreference
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                NotificationType = ENotificationType.OfferReceived,
                EmailEnabled = true,
                PushEnabled = true,
                InAppEnabled = true
            });
            uow.PreferenceRepo.Persisted.Add(new UserNotificationPreference
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                NotificationType = ENotificationType.MatchAccepted,
                EmailEnabled = false,
                PushEnabled = false,
                InAppEnabled = true
            });
            throw new UniqueConstraintViolationException(
                "IX_UserNotificationPreferences_Active_User_Type",
                new InvalidOperationException("Duplicate notification preference."));
        });

        var service = new NotificationService(
            uow,
            new StubEmailSender(),
            NullLogger<NotificationService>.Instance);

        var result = await service.UpdatePreferencesAsync(userId, new UpdateNotificationPreferencesRequest
        {
            Preferences =
            [
                new NotificationPreferenceItemRequest
                {
                    Type = nameof(ENotificationType.OfferReceived),
                    EmailEnabled = false,
                    PushEnabled = true,
                    InAppEnabled = false
                },
                new NotificationPreferenceItemRequest
                {
                    Type = nameof(ENotificationType.ChatMessageReceived),
                    EmailEnabled = true,
                    PushEnabled = false,
                    InAppEnabled = true
                }
            ]
        });

        uow.SaveAttempts.Should().Be(2);
        uow.PreferenceRepo.Pending.Should().BeEmpty();
        uow.DetachedEntities.Should().HaveCount(2);
        uow.PreferenceRepo.Persisted.Should().HaveCount(3);

        var offerPref = result.Preferences.Single(p => p.Type == nameof(ENotificationType.OfferReceived));
        offerPref.EmailEnabled.Should().BeFalse();
        offerPref.PushEnabled.Should().BeTrue();
        offerPref.InAppEnabled.Should().BeFalse();

        var chatPref = result.Preferences.Single(p => p.Type == nameof(ENotificationType.ChatMessageReceived));
        chatPref.EmailEnabled.Should().BeTrue();
        chatPref.PushEnabled.Should().BeFalse();
        chatPref.InAppEnabled.Should().BeTrue();

        var matchAcceptedPref = result.Preferences.Single(p => p.Type == nameof(ENotificationType.MatchAccepted));
        matchAcceptedPref.EmailEnabled.Should().BeFalse();
        matchAcceptedPref.PushEnabled.Should().BeFalse();
        matchAcceptedPref.InAppEnabled.Should().BeTrue();
    }

    [Fact]
    public async Task UpdatePreferencesAsync_RecoversAcrossConsecutiveUniqueConstraintViolations()
    {
        var userId = Guid.NewGuid();
        var uow = new StubUnitOfWork();
        uow.BeforeSaveActions.Enqueue(() =>
        {
            uow.PreferenceRepo.Persisted.Add(new UserNotificationPreference
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                NotificationType = ENotificationType.OfferReceived,
                EmailEnabled = true,
                PushEnabled = true,
                InAppEnabled = true
            });
            throw new UniqueConstraintViolationException(
                "IX_UserNotificationPreferences_Active_User_Type",
                new InvalidOperationException("First concurrent insert."));
        });
        uow.BeforeSaveActions.Enqueue(() =>
        {
            uow.PreferenceRepo.Persisted.Add(new UserNotificationPreference
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                NotificationType = ENotificationType.ChatMessageReceived,
                EmailEnabled = true,
                PushEnabled = true,
                InAppEnabled = true
            });
            throw new UniqueConstraintViolationException(
                "IX_UserNotificationPreferences_Active_User_Type",
                new InvalidOperationException("Second concurrent insert."));
        });

        var service = new NotificationService(
            uow,
            new StubEmailSender(),
            NullLogger<NotificationService>.Instance);

        var result = await service.UpdatePreferencesAsync(userId, new UpdateNotificationPreferencesRequest
        {
            Preferences =
            [
                new NotificationPreferenceItemRequest
                {
                    Type = nameof(ENotificationType.OfferReceived),
                    EmailEnabled = false,
                    PushEnabled = false,
                    InAppEnabled = true
                },
                new NotificationPreferenceItemRequest
                {
                    Type = nameof(ENotificationType.ChatMessageReceived),
                    EmailEnabled = false,
                    PushEnabled = true,
                    InAppEnabled = false
                }
            ]
        });

        uow.SaveAttempts.Should().Be(3);
        uow.PreferenceRepo.Pending.Should().BeEmpty();
        uow.PreferenceRepo.Persisted.Should().HaveCount(2);
        result.Preferences.Single(p => p.Type == nameof(ENotificationType.OfferReceived)).EmailEnabled.Should().BeFalse();
        result.Preferences.Single(p => p.Type == nameof(ENotificationType.ChatMessageReceived)).PushEnabled.Should().BeTrue();
    }

    [Fact]
    public async Task UpdatePreferencesAsync_WhenUniqueConstraintViolationPersistsPastMaxAttempts_DetachesAndRethrows()
    {
        var userId = Guid.NewGuid();
        var uow = new StubUnitOfWork();
        for (var i = 0; i < 3; i++)
        {
            uow.BeforeSaveActions.Enqueue(() => throw new UniqueConstraintViolationException(
                "IX_UserNotificationPreferences_Active_User_Type",
                new InvalidOperationException("Persistent unique violation.")));
        }

        var service = new NotificationService(
            uow,
            new StubEmailSender(),
            NullLogger<NotificationService>.Instance);

        var act = () => service.UpdatePreferencesAsync(userId, new UpdateNotificationPreferencesRequest
        {
            Preferences =
            [
                new NotificationPreferenceItemRequest
                {
                    Type = nameof(ENotificationType.OfferReceived),
                    EmailEnabled = false,
                    PushEnabled = true,
                    InAppEnabled = true
                }
            ]
        });

        await act.Should().ThrowAsync<UniqueConstraintViolationException>();
        uow.SaveAttempts.Should().Be(3);
        uow.PreferenceRepo.Pending.Should().BeEmpty();
        uow.DetachedEntities.Should().HaveCount(3);
    }

    [Fact]
    public async Task UpdatePreferencesAsync_WhenDepartureReminderUpdateFails_RollsBackPreferenceChangesAtomically()
    {
        var userId = Guid.NewGuid();
        var uow = new StubUnitOfWork();
        uow.PreferenceRepo.Persisted.Add(new UserNotificationPreference
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            NotificationType = ENotificationType.OfferReceived,
            EmailEnabled = true,
            PushEnabled = true,
            InAppEnabled = true
        });
        uow.PreferenceRepo.DepartureReminderMinutes = "1440,60";
        uow.PreferenceRepo.ThrowOnUpdateDepartureReminder = true;

        var service = new NotificationService(
            uow,
            new StubEmailSender(),
            NullLogger<NotificationService>.Instance);

        var act = () => service.UpdatePreferencesAsync(userId, new UpdateNotificationPreferencesRequest
        {
            Preferences =
            [
                new NotificationPreferenceItemRequest
                {
                    Type = nameof(ENotificationType.OfferReceived),
                    EmailEnabled = false,
                    PushEnabled = false,
                    InAppEnabled = true
                },
                new NotificationPreferenceItemRequest
                {
                    Type = nameof(ENotificationType.ChatMessageReceived),
                    EmailEnabled = false,
                    PushEnabled = true,
                    InAppEnabled = false
                }
            ],
            DepartureReminderMinutes = [30]
        });

        await act.Should().ThrowAsync<InvalidOperationException>();

        uow.TransactionCount.Should().Be(1);
        uow.CommittedTransactions.Should().Be(0);
        uow.RolledBackTransactions.Should().Be(1);
        uow.SaveAttempts.Should().Be(1);

        uow.PreferenceRepo.Persisted.Should().ContainSingle();
        var persistedOffer = uow.PreferenceRepo.Persisted.Single();
        persistedOffer.NotificationType.Should().Be(ENotificationType.OfferReceived);
        persistedOffer.EmailEnabled.Should().BeTrue();
        persistedOffer.PushEnabled.Should().BeTrue();
        persistedOffer.InAppEnabled.Should().BeTrue();
        uow.PreferenceRepo.DepartureReminderMinutes.Should().Be("1440,60");
    }

    [Fact]
    public async Task UpdatePreferencesAsync_WithDepartureReminderMinutes_CommitsInSingleTransactionWithoutRedundantSave()
    {
        var userId = Guid.NewGuid();
        var uow = new StubUnitOfWork();
        var service = new NotificationService(
            uow,
            new StubEmailSender(),
            NullLogger<NotificationService>.Instance);

        var result = await service.UpdatePreferencesAsync(userId, new UpdateNotificationPreferencesRequest
        {
            Preferences =
            [
                new NotificationPreferenceItemRequest
                {
                    Type = nameof(ENotificationType.OfferReceived),
                    EmailEnabled = false,
                    PushEnabled = true,
                    InAppEnabled = true
                }
            ],
            DepartureReminderMinutes = [30, 120]
        });

        uow.TransactionCount.Should().Be(1);
        uow.CommittedTransactions.Should().Be(1);
        uow.RolledBackTransactions.Should().Be(0);
        uow.SaveAttempts.Should().Be(1);
        uow.PreferenceRepo.UpdateDepartureReminderCallCount.Should().Be(1);
        uow.PreferenceRepo.DepartureReminderMinutes.Should().Be("120,30");

        result.DepartureReminderMinutes.Should().Equal([120, 30]);
        result.Preferences.Single(p => p.Type == nameof(ENotificationType.OfferReceived)).EmailEnabled.Should().BeFalse();
    }

    [Fact]
    public async Task UpdatePreferencesAsync_WhenUniqueViolationOccursWithDepartureReminderMinutes_RetriesTransactionAtomically()
    {
        var userId = Guid.NewGuid();
        var uow = new StubUnitOfWork();
        uow.BeforeSaveActions.Enqueue(() =>
        {
            uow.PreferenceRepo.Persisted.Add(new UserNotificationPreference
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                NotificationType = ENotificationType.OfferReceived,
                EmailEnabled = true,
                PushEnabled = true,
                InAppEnabled = true
            });
            throw new UniqueConstraintViolationException(
                "IX_UserNotificationPreferences_Active_User_Type",
                new InvalidOperationException("Duplicate notification preference."));
        });

        var service = new NotificationService(
            uow,
            new StubEmailSender(),
            NullLogger<NotificationService>.Instance);

        var result = await service.UpdatePreferencesAsync(userId, new UpdateNotificationPreferencesRequest
        {
            Preferences =
            [
                new NotificationPreferenceItemRequest
                {
                    Type = nameof(ENotificationType.OfferReceived),
                    EmailEnabled = false,
                    PushEnabled = true,
                    InAppEnabled = false
                }
            ],
            DepartureReminderMinutes = [60]
        });

        uow.TransactionCount.Should().Be(2);
        uow.RolledBackTransactions.Should().Be(1);
        uow.CommittedTransactions.Should().Be(1);
        uow.SaveAttempts.Should().Be(2);
        uow.PreferenceRepo.UpdateDepartureReminderCallCount.Should().Be(1);
        uow.PreferenceRepo.DepartureReminderMinutes.Should().Be("60");
        result.DepartureReminderMinutes.Should().Equal([60]);
        result.Preferences.Single(p => p.Type == nameof(ENotificationType.OfferReceived)).EmailEnabled.Should().BeFalse();
    }

    [Fact]
    public void SerializeParams_With500CharEstonianValues_ProducesCompactValidJsonWithinLimit()
    {
        var estonian500 = BuildRepeatedText("äöüõšžÄÖÜÕŠŽ ", 500);
        estonian500.Length.Should().Be(500);

        var testCases = new[]
        {
            new Dictionary<string, string> { ["reason"] = estonian500 },
            new Dictionary<string, string> { ["note"] = estonian500 },
            new Dictionary<string, string> { ["reason"] = estonian500, ["originCity"] = "Pärnu", ["destinationCity"] = "Võru" }
        };

        foreach (var parameters in testCases)
        {
            var json = NotificationTemplate.SerializeParams(parameters);

            json.Should().NotBeNull();
            json!.Length.Should().BeLessThanOrEqualTo(NotificationTemplate.MaxSerializedParamsLength);
            json.Should().NotContain(@"\u00e4");
            json.Should().Contain("äöüõšž");

            var roundTripped = NotificationTemplate.DeserializeParams(json);
            roundTripped.Should().NotBeNull();
            roundTripped.Should().BeEquivalentTo(parameters);
        }
    }

    [Fact]
    public void SerializeParams_WhenPayloadExceedsMaxLength_TruncatesSafelyWithoutCorruptingJsonOrSurrogatePairs()
    {
        // 1. Oversized multi-kilobyte Estonian text
        var oversizedEstonian = BuildRepeatedText("Tere õhtust! Üks äge sõit Pärnust Võrru. ", 3500);
        var boundedEstonian = NotificationTemplate.SerializeParams(new Dictionary<string, string>
        {
            ["reason"] = oversizedEstonian
        });

        boundedEstonian.Should().NotBeNull();
        boundedEstonian!.Length.Should().BeLessThanOrEqualTo(NotificationTemplate.MaxSerializedParamsLength);
        var parsedEstonian = NotificationTemplate.DeserializeParams(boundedEstonian);
        parsedEstonian.Should().NotBeNull();
        parsedEstonian!["reason"].Should().NotBeEmpty();
        oversizedEstonian.Should().StartWith(parsedEstonian["reason"]);

        // 2. 500 control characters (each escapes to 6 chars \u0001 -> 3000+ chars raw)
        var controlChars = new string('\u0001', 500);
        var boundedControls = NotificationTemplate.SerializeParams(new Dictionary<string, string>
        {
            ["reason"] = controlChars
        });

        boundedControls.Should().NotBeNull();
        boundedControls!.Length.Should().BeLessThanOrEqualTo(NotificationTemplate.MaxSerializedParamsLength);
        var parsedControls = NotificationTemplate.DeserializeParams(boundedControls);
        parsedControls.Should().NotBeNull();
        parsedControls!["reason"].Should().NotBeEmpty();
        controlChars.Should().StartWith(parsedControls["reason"]);

        // 3. Surrogate-pair emojis near truncation boundary must never leave an unpaired surrogate
        var emojis = string.Concat(Enumerable.Repeat("🚗", 1500));
        var boundedEmojis = NotificationTemplate.SerializeParams(new Dictionary<string, string>
        {
            ["note"] = emojis
        });

        boundedEmojis.Should().NotBeNull();
        boundedEmojis!.Length.Should().BeLessThanOrEqualTo(NotificationTemplate.MaxSerializedParamsLength);
        var parsedEmojis = NotificationTemplate.DeserializeParams(boundedEmojis);
        parsedEmojis.Should().NotBeNull();
        var note = parsedEmojis!["note"];
        note.Should().NotBeEmpty();
        char.IsHighSurrogate(note[^1]).Should().BeFalse();
        char.IsLowSurrogate(note[0]).Should().BeFalse();

        // 4. Keys alone exceeding maxLength drop keys gracefully and stay valid JSON or null
        var manyKeys = Enumerable.Range(1, 10)
            .ToDictionary(i => $"veryLongParameterKeyName_{i:00}", _ => "value");
        var boundedKeys = NotificationTemplate.SerializeParams(manyKeys, maxLength: 64);
        boundedKeys.Should().NotBeNull();
        boundedKeys!.Length.Should().BeLessThanOrEqualTo(64);
        NotificationTemplate.DeserializeParams(boundedKeys).Should().NotBeNull();

        var impossibleKey = new Dictionary<string, string> { [new string('k', 80)] = "v" };
        NotificationTemplate.SerializeParams(impossibleKey, maxLength: 32).Should().BeNull();
    }

    [Fact]
    public async Task NotifyTemplatedAsync_With500CharEstonianReasonAndNote_PersistsBoundedParamsAndDeliversAllChannels()
    {
        var userId = Guid.NewGuid();
        var uow = new StubUnitOfWork { EnforceTemplateParamsMaxLength = true };
        uow.NotificationRepo.Recipients[userId] = new NotificationRecipientInfo(userId, "user@test.ee", "Kati Kask", "et");
        uow.DeviceRepo.Targets[userId] = [new UserPushTarget(userId, "Android", "fcm-token-1", "et")];

        var emailSender = new StubEmailSender();
        var realtimeNotifier = new RecordingRealtimeNotifier();
        var pushSender = new RecordingPushNotificationSender();

        var service = new NotificationService(
            uow,
            emailSender,
            NullLogger<NotificationService>.Instance,
            realtimeNotifier,
            pushSender);

        var estonian500 = BuildRepeatedText("äöüõšžÄÖÜÕŠŽ Pärnu-Võru ", 500);
        var oversized3000 = BuildRepeatedText("äöüõšž ", 3000);

        await service.NotifyTemplatedAsync(
            userId,
            ENotificationType.MatchCancelled,
            new NotificationTemplate(NotificationContentKey.NoShowDisputed, new Dictionary<string, string> { ["reason"] = estonian500 }));

        await service.NotifyTemplatedAsync(
            userId,
            ENotificationType.MatchCancelled,
            new NotificationTemplate(NotificationContentKey.NoShowDismissed, new Dictionary<string, string> { ["note"] = estonian500 }));

        await service.NotifyTemplatedAsync(
            userId,
            ENotificationType.MatchCancelled,
            new NotificationTemplate(NotificationContentKey.MatchCancelled, new Dictionary<string, string> { ["reason"] = estonian500 }));

        await service.NotifyManyTemplatedAsync(
            ENotificationType.MatchCancelled,
            [
                new NotificationRecipientPayload(
                    userId,
                    "user@test.ee",
                    "Kati Kask",
                    "Cancelled",
                    "Cancelled",
                    Template: new NotificationTemplate(NotificationContentKey.MatchCancelled, new Dictionary<string, string> { ["reason"] = oversized3000 }),
                    PreferredLocale: "et")
            ]);

        uow.NotificationRepo.Persisted.Should().HaveCount(4);
        uow.NotificationRepo.Persisted.Should().OnlyContain(n =>
            n.TemplateParamsJson != null && n.TemplateParamsJson.Length <= NotificationTemplate.MaxSerializedParamsLength);

        realtimeNotifier.Created.Should().HaveCount(4);
        realtimeNotifier.Created[0].Notification.TemplateParams!["reason"].Should().Be(estonian500);
        realtimeNotifier.Created[1].Notification.TemplateParams!["note"].Should().Be(estonian500);
        realtimeNotifier.Created[2].Notification.TemplateParams!["reason"].Should().Be(estonian500);
        realtimeNotifier.Created[3].Notification.TemplateParams!["reason"].Should().NotBeEmpty();

        emailSender.Sent.Should().HaveCount(4);
        pushSender.Sent.Should().HaveCount(4);
    }

    private static string BuildRepeatedText(string seed, int targetLength)
    {
        var repeated = string.Concat(Enumerable.Repeat(seed, (targetLength / seed.Length) + 1));
        return repeated[..targetLength];
    }

    private sealed class RecordingRealtimeNotifier : IRealtimeNotifier
    {
        public List<(Guid RecipientUserId, NotificationModel Notification)> Created { get; } = [];

        public Task NotifyChatMessageReceivedAsync(Guid transportId, ChatMessageModel message, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public Task NotifyNotificationCreatedAsync(Guid recipientUserId, NotificationModel notification, CancellationToken cancellationToken = default)
        {
            Created.Add((recipientUserId, notification));
            return Task.CompletedTask;
        }

        public Task NotifyMatchStatusChangedAsync(IReadOnlyCollection<Guid> participantUserIds, MatchStatusChangedEvent matchStatusChanged, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;
    }

    private sealed class RecordingPushNotificationSender : IPushNotificationSender
    {
        public List<PushNotificationMessage> Sent { get; } = [];

        public Task SendAsync(PushNotificationMessage message, CancellationToken cancellationToken = default)
        {
            Sent.Add(message);
            return Task.CompletedTask;
        }
    }

    private sealed class ThrowingRealtimeNotifier : IRealtimeNotifier
    {
        public Task NotifyChatMessageReceivedAsync(Guid transportId, ChatMessageModel message, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("Simulated realtime failure.");

        public Task NotifyNotificationCreatedAsync(Guid recipientUserId, NotificationModel notification, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("Simulated realtime failure.");

        public Task NotifyMatchStatusChangedAsync(IReadOnlyCollection<Guid> participantUserIds, MatchStatusChangedEvent matchStatusChanged, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("Simulated realtime failure.");
    }

    private sealed class StubEmailSender : IEmailSender
    {
        public List<EmailMessage> Sent { get; } = [];

        public Task SendAsync(EmailMessage message, CancellationToken cancellationToken = default)
        {
            Sent.Add(message);
            return Task.CompletedTask;
        }
    }

    private sealed class StubUnitOfWork : IUnitOfWork
    {
        private readonly List<Action> _activeTransactionRollbacks = [];

        public bool ThrowOnNextSave { get; set; }
        public bool EnforceTemplateParamsMaxLength { get; set; }
        public int SaveAttempts { get; private set; }
        public int TransactionCount { get; private set; }
        public int CommittedTransactions { get; private set; }
        public int RolledBackTransactions { get; private set; }
        public Queue<Action> BeforeSaveActions { get; } = new();
        public List<object> DetachedEntities { get; } = [];
        public StubNotificationRepository NotificationRepo { get; } = new();
        public StubNotificationPreferenceRepository PreferenceRepo { get; }
        public StubUserDeviceRepository DeviceRepo { get; } = new();

        public StubUnitOfWork()
        {
            PreferenceRepo = new StubNotificationPreferenceRepository(RecordRollback);
        }

        private void RecordRollback(Action rollbackAction) => _activeTransactionRollbacks.Add(rollbackAction);

        public ILocationRepository Locations => throw new NotSupportedException();
        public IVehicleRepository Vehicles => throw new NotSupportedException();
        public ITransportNeedRepository TransportNeeds => throw new NotSupportedException();
        public ITransportOfferRepository TransportOffers => throw new NotSupportedException();
        public ITransportRepository Transports => throw new NotSupportedException();
        public IChatMessageRepository ChatMessages => throw new NotSupportedException();
        public INotificationRepository Notifications => NotificationRepo;
        public INotificationPreferenceRepository NotificationPreferences => PreferenceRepo;
        public IDepartureReminderLogRepository DepartureReminderLogs => throw new NotSupportedException();
        public ITripShareRepository TripShares => throw new NotSupportedException();
        public IUserDeviceRepository UserDevices => DeviceRepo;
        public IReviewRepository Reviews => throw new NotSupportedException();
        public IReportRepository Reports => throw new NotSupportedException();
        public IFaqRepository Faqs => throw new NotSupportedException();
        public ISavedAlertRepository SavedAlerts => throw new NotSupportedException();
        public IUserBlockRepository UserBlocks => throw new NotSupportedException();
        public IRefreshTokenRepository RefreshTokens => throw new NotSupportedException();
        public IUserRepository Users => throw new NotSupportedException();

        public Schedule AddSchedule(Schedule schedule) => throw new NotSupportedException();

        public void Detach(object entity)
        {
            DetachedEntities.Add(entity);
            if (entity is Notification n)
            {
                NotificationRepo.Pending.Remove(n);
            }
            else if (entity is UserNotificationPreference p)
            {
                PreferenceRepo.Pending.Remove(p);
                PreferenceRepo.TrackedCopies.Remove(p);
            }
        }

        public void ClearChangeTracker()
        {
            NotificationRepo.Pending.Clear();
            PreferenceRepo.Pending.Clear();
            PreferenceRepo.TrackedCopies.Clear();
        }

        public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
        {
            SaveAttempts++;

            if (ThrowOnNextSave)
            {
                ThrowOnNextSave = false;
                throw new InvalidOperationException("Simulated transient DB failure.");
            }

            if (BeforeSaveActions.TryDequeue(out var beforeSave))
            {
                beforeSave();
            }

            foreach (var pendingPref in PreferenceRepo.Pending)
            {
                if (PreferenceRepo.Persisted.Any(p => !p.IsDeleted && p.UserId == pendingPref.UserId && p.NotificationType == pendingPref.NotificationType))
                {
                    throw new UniqueConstraintViolationException(
                        "IX_UserNotificationPreferences_Active_User_Type",
                        new InvalidOperationException("Duplicate notification preference."));
                }
            }

            foreach (var pendingNotif in NotificationRepo.Pending)
            {
                if (EnforceTemplateParamsMaxLength
                    && pendingNotif.TemplateParamsJson is { Length: > NotificationTemplate.MaxSerializedParamsLength })
                {
                    throw new InvalidOperationException(
                        $"22001: value too long for type character varying({NotificationTemplate.MaxSerializedParamsLength}).");
                }
            }

            var saved = NotificationRepo.Pending.Count + PreferenceRepo.Pending.Count + PreferenceRepo.TrackedCopies.Count;
            NotificationRepo.Persisted.AddRange(NotificationRepo.Pending);
            NotificationRepo.Pending.Clear();
            PreferenceRepo.CommitTracked();
            return Task.FromResult(saved);
        }

        public async Task<T> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<T>> action, CancellationToken cancellationToken = default)
        {
            TransactionCount++;
            _activeTransactionRollbacks.Clear();
            try
            {
                var result = await action(cancellationToken);
                _activeTransactionRollbacks.Clear();
                CommittedTransactions++;
                return result;
            }
            catch
            {
                for (var i = _activeTransactionRollbacks.Count - 1; i >= 0; i--)
                {
                    _activeTransactionRollbacks[i]();
                }

                _activeTransactionRollbacks.Clear();
                RolledBackTransactions++;
                throw;
            }
        }

        public Task<ServiceResult> ExecuteInTransactionAsync(Func<CancellationToken, Task<ServiceResult>> action, CancellationToken cancellationToken = default) =>
            action(cancellationToken);

        public Task<ServiceResult<T>> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<ServiceResult<T>>> action, CancellationToken cancellationToken = default) where T : notnull =>
            action(cancellationToken);
    }

    private sealed class StubNotificationRepository : INotificationRepository
    {
        public List<Notification> Pending { get; } = [];
        public List<Notification> Persisted { get; } = [];
        public Dictionary<Guid, NotificationRecipientInfo> Recipients { get; } = [];

        public Notification Add(Notification notification)
        {
            Pending.Add(notification);
            return notification;
        }

        public Task<NotificationRecipientInfo?> GetRecipientInfoAsync(Guid userId, CancellationToken cancellationToken = default) =>
            Task.FromResult(Recipients.GetValueOrDefault(userId));

        public Task<IReadOnlyDictionary<Guid, string?>> GetPreferredLocalesAsync(IReadOnlyCollection<Guid> userIds, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyDictionary<Guid, string?>>(
                userIds.ToDictionary(id => id, id => Recipients.GetValueOrDefault(id)?.PreferredLocale));

        public Task<PagedResult<NotificationModel>> GetForUserAsync(Guid userId, int page, int pageSize, bool unreadOnly = false, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<int> GetUnreadCountAsync(Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<Notification?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<int> MarkAllAsReadAsync(Guid userId, DateTime readAtUtc, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<HashSet<Guid>> GetNotifiedUserIdsForTransportAsync(Guid transportId, Guid passengerUserId, Guid driverUserId, ENotificationType type, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private sealed class StubNotificationPreferenceRepository(Action<Action> recordRollback) : INotificationPreferenceRepository
    {
        public List<UserNotificationPreference> Pending { get; } = [];
        public List<UserNotificationPreference> Persisted { get; } = [];
        public List<UserNotificationPreference> TrackedCopies { get; } = [];
        public string? DepartureReminderMinutes { get; set; }
        public bool ThrowOnUpdateDepartureReminder { get; set; }
        public int UpdateDepartureReminderCallCount { get; private set; }

        public void CommitTracked()
        {
            foreach (var copy in TrackedCopies)
            {
                var target = Persisted.Single(p => p.Id == copy.Id);
                var prevEmail = target.EmailEnabled;
                var prevPush = target.PushEnabled;
                var prevInApp = target.InAppEnabled;
                recordRollback(() =>
                {
                    target.EmailEnabled = prevEmail;
                    target.PushEnabled = prevPush;
                    target.InAppEnabled = prevInApp;
                });
                target.EmailEnabled = copy.EmailEnabled;
                target.PushEnabled = copy.PushEnabled;
                target.InAppEnabled = copy.InAppEnabled;
            }

            TrackedCopies.Clear();
            foreach (var added in Pending)
            {
                Persisted.Add(added);
                recordRollback(() => Persisted.Remove(added));
            }

            Pending.Clear();
        }

        public Task<NotificationChannelPreference> GetEffectivePreferenceAsync(Guid userId, ENotificationType type, CancellationToken cancellationToken = default) =>
            Task.FromResult(NotificationChannelPreference.Default);

        public Task<IReadOnlyDictionary<Guid, NotificationChannelPreference>> GetEffectivePreferencesAsync(IReadOnlyCollection<Guid> userIds, ENotificationType type, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyDictionary<Guid, NotificationChannelPreference>>(
                userIds.ToDictionary(id => id, _ => NotificationChannelPreference.Default));

        public Task<IReadOnlyList<UserNotificationPreference>> GetAllForUserReadOnlyAsync(Guid userId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<UserNotificationPreference>>(
                Persisted.Where(p => !p.IsDeleted && p.UserId == userId).ToList());

        public Task<IReadOnlyList<UserNotificationPreference>> GetAllForUserForUpdateAsync(Guid userId, CancellationToken cancellationToken = default)
        {
            var copies = Persisted
                .Where(p => !p.IsDeleted && p.UserId == userId)
                .Select(p =>
                {
                    var copy = new UserNotificationPreference
                    {
                        Id = p.Id,
                        UserId = p.UserId,
                        NotificationType = p.NotificationType,
                        EmailEnabled = p.EmailEnabled,
                        PushEnabled = p.PushEnabled,
                        InAppEnabled = p.InAppEnabled
                    };
                    if (p.IsDeleted)
                    {
                        copy.SoftDelete(p.DeletedAt ?? DateTime.UtcNow);
                    }

                    return copy;
                })
                .ToList();
            TrackedCopies.AddRange(copies);
            return Task.FromResult<IReadOnlyList<UserNotificationPreference>>(copies);
        }

        public UserNotificationPreference Add(UserNotificationPreference preference)
        {
            Pending.Add(preference);
            return preference;
        }

        public Task<int> SoftDeleteByUserIdAsync(Guid userId, DateTime deletedAtUtc, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<string?> GetDepartureReminderMinutesRawAsync(Guid userId, CancellationToken cancellationToken = default) => Task.FromResult(DepartureReminderMinutes);

        public Task UpdateDepartureReminderMinutesRawAsync(Guid userId, string serializedMinutes, DateTime modifiedAtUtc, CancellationToken cancellationToken = default)
        {
            UpdateDepartureReminderCallCount++;
            if (ThrowOnUpdateDepartureReminder)
            {
                throw new InvalidOperationException("Simulated failure updating DepartureReminderMinutes.");
            }

            var previous = DepartureReminderMinutes;
            recordRollback(() => DepartureReminderMinutes = previous);
            DepartureReminderMinutes = serializedMinutes;
            return Task.CompletedTask;
        }
    }

    private sealed class StubUserDeviceRepository : IUserDeviceRepository
    {
        public Dictionary<Guid, IReadOnlyList<UserPushTarget>> Targets { get; } = [];

        public Task<IReadOnlyList<UserPushTarget>> GetPushTargetsForUserAsync(Guid userId, CancellationToken cancellationToken = default) =>
            Task.FromResult(Targets.GetValueOrDefault(userId) ?? []);

        public Task<IReadOnlyList<UserPushTarget>> GetPushTargetsForUsersAsync(IReadOnlyCollection<Guid> userIds, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<UserPushTarget>>(
                userIds.SelectMany(id => Targets.GetValueOrDefault(id) ?? []).ToList());

        public Task<PagedResult<UserDeviceModel>> GetPagedForUserAsync(Guid userId, int page, int pageSize, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<UserDevice?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<UserDevice?> GetActiveByPushTokenAsync(string pushToken, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<UserDevice?> GetActiveByUserAndPushTokenAsync(Guid userId, string pushToken, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public UserDevice Add(UserDevice device) => throw new NotSupportedException();
        public void Detach(UserDevice device) => throw new NotSupportedException();
        public Task<int> SoftDeleteByUserIdAsync(Guid userId, DateTime deletedAtUtc, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<int> SoftDeleteBySessionFamilyAsync(Guid userId, Guid sessionFamilyId, DateTime deletedAtUtc, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<int> SoftDeleteOtherSessionFamiliesAsync(Guid userId, Guid currentSessionFamilyId, DateTime deletedAtUtc, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<int> SoftDeleteByPushTokenAsync(string pushToken, DateTime deletedAtUtc, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}
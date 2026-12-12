using System.Collections.Concurrent;
using System.Net.Sockets;
using FluentAssertions;
using MailKit;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using MimeKit;
using RideShare.Application.Interfaces;
using RideShare.Infrastructure.Services;
using Xunit;

namespace RideShare.UnitTests;

public class EmailBackgroundServiceTests
{
    private static EmailMessage CreateMessage(string subject = "Test Subject", string toEmail = "user@rideshare.ee") =>
        new(toEmail, "Test User", subject, "Body content");

    private static (EmailBackgroundService Service, QueuedEmailSender Queue, ServiceProvider Provider) CreateService(
        IEmailTransport transport,
        EmailOptions? options = null,
        Func<TimeSpan, CancellationToken, Task>? delayAsync = null)
    {
        var services = new ServiceCollection();
        services.AddSingleton(transport);
        var provider = services.BuildServiceProvider();

        var queue = new QueuedEmailSender(NullLogger<QueuedEmailSender>.Instance);
        var service = new EmailBackgroundService(
            queue,
            provider.GetRequiredService<IServiceScopeFactory>(),
            NullLogger<EmailBackgroundService>.Instance,
            Options.Create(options ?? new EmailOptions()),
            delayAsync);

        return (service, queue, provider);
    }

    [Fact]
    public async Task ExecuteAsync_RetriesTransientSmtpFailureWithExponentialBackoff_AndSucceeds()
    {
        var recordedDelays = new List<TimeSpan>();
        var delivered = new TaskCompletionSource<EmailMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        var attempt = 0;

        var transport = new DelegateEmailTransport((msg, _) =>
        {
            attempt++;
            if (attempt == 1)
            {
                throw new SmtpCommandException(
                    SmtpErrorCode.UnexpectedStatusCode,
                    SmtpStatusCode.ServiceNotAvailable,
                    "421 Service temporarily unavailable");
            }

            if (attempt == 2)
            {
                throw new SmtpProtocolException("Connection reset by peer", ProtocolErrorType.UnexpectedDisconnect);
            }

            if (attempt == 3)
            {
                throw new IOException("Transient network I/O error");
            }

            delivered.TrySetResult(msg);
            return Task.CompletedTask;
        });

        var options = new EmailOptions
        {
            MaxRetryAttempts = 3,
            InitialRetryDelay = TimeSpan.FromSeconds(2),
            MaxRetryDelay = TimeSpan.FromSeconds(5)
        };

        var (service, queue, provider) = CreateService(
            transport,
            options,
            (delay, _) =>
            {
                recordedDelays.Add(delay);
                return Task.CompletedTask;
            });

        using (provider)
        {
            await service.StartAsync(CancellationToken.None);
            await queue.SendAsync(CreateMessage("Reset password"));

            var result = await delivered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            result.Subject.Should().Be("Reset password");

            await service.StopAsync(CancellationToken.None);
        }

        attempt.Should().Be(4);
        recordedDelays.Should().Equal(
            TimeSpan.FromSeconds(2),
            TimeSpan.FromSeconds(4),
            TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task ExecuteAsync_DropsMessageAfterMaxRetries_AndProcessesSubsequentMessages()
    {
        var secondDelivered = new TaskCompletionSource<EmailMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        var attemptsBySubject = new ConcurrentDictionary<string, int>();

        var transport = new DelegateEmailTransport((msg, _) =>
        {
            attemptsBySubject.AddOrUpdate(msg.Subject, 1, (_, count) => count + 1);
            if (msg.Subject == "AlwaysFails")
            {
                throw new SocketException((int)SocketError.TimedOut);
            }

            secondDelivered.TrySetResult(msg);
            return Task.CompletedTask;
        });

        var options = new EmailOptions
        {
            MaxRetryAttempts = 2,
            InitialRetryDelay = TimeSpan.FromMilliseconds(1),
            MaxRetryDelay = TimeSpan.FromMilliseconds(5)
        };

        var (service, queue, provider) = CreateService(
            transport,
            options,
            (_, _) => Task.CompletedTask);

        using (provider)
        {
            await service.StartAsync(CancellationToken.None);
            await queue.SendAsync(CreateMessage("AlwaysFails"));
            await queue.SendAsync(CreateMessage("SucceedsAfter"));

            var delivered = await secondDelivered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            delivered.Subject.Should().Be("SucceedsAfter");

            await service.StopAsync(CancellationToken.None);
        }

        attemptsBySubject["AlwaysFails"].Should().Be(3); // 1 initial + 2 retries
        attemptsBySubject["SucceedsAfter"].Should().Be(1);
    }

    [Fact]
    public async Task ExecuteAsync_SkipsRetriesOnPermanentSmtpAndConfigurationErrors()
    {
        var secondDelivered = new TaskCompletionSource<EmailMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        var attemptsBySubject = new ConcurrentDictionary<string, int>();
        var delayCount = 0;

        var transport = new DelegateEmailTransport((msg, _) =>
        {
            attemptsBySubject.AddOrUpdate(msg.Subject, 1, (_, count) => count + 1);
            return msg.Subject switch
            {
                "Permanent550" => throw new SmtpCommandException(
                    SmtpErrorCode.RecipientNotAccepted,
                    SmtpStatusCode.MailboxUnavailable,
                    "550 User unknown"),
                "InvalidConfig" => throw new InvalidOperationException("Email:SmtpHost must be configured."),
                "InvalidAddress" => throw new ParseException("Invalid mailbox syntax", 0, 0),
                "BadAuth" => throw new AuthenticationException("Invalid SMTP credentials"),
                _ => CompleteAndReturn(msg)
            };

            Task CompleteAndReturn(EmailMessage m)
            {
                secondDelivered.TrySetResult(m);
                return Task.CompletedTask;
            }
        });

        var (service, queue, provider) = CreateService(
            transport,
            new EmailOptions { MaxRetryAttempts = 3 },
            (_, _) =>
            {
                Interlocked.Increment(ref delayCount);
                return Task.CompletedTask;
            });

        using (provider)
        {
            await service.StartAsync(CancellationToken.None);
            await queue.SendAsync(CreateMessage("Permanent550"));
            await queue.SendAsync(CreateMessage("InvalidConfig"));
            await queue.SendAsync(CreateMessage("InvalidAddress"));
            await queue.SendAsync(CreateMessage("BadAuth"));
            await queue.SendAsync(CreateMessage("HealthyMessage"));

            var delivered = await secondDelivered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            delivered.Subject.Should().Be("HealthyMessage");

            await service.StopAsync(CancellationToken.None);
        }

        attemptsBySubject["Permanent550"].Should().Be(1);
        attemptsBySubject["InvalidConfig"].Should().Be(1);
        attemptsBySubject["InvalidAddress"].Should().Be(1);
        attemptsBySubject["BadAuth"].Should().Be(1);
        attemptsBySubject["HealthyMessage"].Should().Be(1);
        delayCount.Should().Be(0);
    }

    [Fact]
    public async Task ExecuteAsync_WithSmtpEmailSender_DoesNotRetryMissingHostOrInvalidRecipientAddress()
    {
        var smtpSender = new SmtpEmailSender(Options.Create(new EmailOptions
        {
            SmtpHost = null,
            FromEmail = "noreply@rideshare.ee"
        }));

        var delayCount = 0;
        var (service, queue, provider) = CreateService(
            smtpSender,
            new EmailOptions { MaxRetryAttempts = 3 },
            (_, _) =>
            {
                Interlocked.Increment(ref delayCount);
                return Task.CompletedTask;
            });

        using (provider)
        {
            await service.StartAsync(CancellationToken.None);
            await queue.SendAsync(CreateMessage("MissingHost"));
            await service.StopAsync(CancellationToken.None);
        }

        delayCount.Should().Be(0);

        var smtpWithHost = new SmtpEmailSender(Options.Create(new EmailOptions
        {
            SmtpHost = "localhost",
            FromEmail = "noreply@rideshare.ee"
        }));
        var (service2, queue2, provider2) = CreateService(
            smtpWithHost,
            new EmailOptions { MaxRetryAttempts = 3 },
            (_, _) =>
            {
                Interlocked.Increment(ref delayCount);
                return Task.CompletedTask;
            });

        using (provider2)
        {
            await service2.StartAsync(CancellationToken.None);
            await queue2.SendAsync(CreateMessage("InvalidEmail", toEmail: "not-a-valid-email-address"));
            await service2.StopAsync(CancellationToken.None);
        }

        delayCount.Should().Be(0);
    }

    [Fact]
    public async Task StopAsync_CompletesQueueAndDrainsInFlightAndBufferedMessages()
    {
        var firstSendEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseFirstSend = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var deliveredSubjects = new ConcurrentQueue<string>();

        var transport = new DelegateEmailTransport(async (msg, ct) =>
        {
            if (msg.Subject == "Msg-1")
            {
                firstSendEntered.TrySetResult();
                await releaseFirstSend.Task.WaitAsync(ct);
            }

            deliveredSubjects.Enqueue(msg.Subject);
        });

        var (service, queue, provider) = CreateService(
            transport,
            new EmailOptions { ShutdownDrainTimeout = TimeSpan.FromSeconds(5) });

        using (provider)
        {
            await service.StartAsync(CancellationToken.None);
            await queue.SendAsync(CreateMessage("Msg-1"));
            await firstSendEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));

            await queue.SendAsync(CreateMessage("Msg-2"));
            await queue.SendAsync(CreateMessage("Msg-3"));
            await queue.SendAsync(CreateMessage("Msg-4"));

            var stopTask = service.StopAsync(CancellationToken.None);

            // Queue writer is completed immediately on StopAsync; late writes are dropped without throwing.
            await queue.SendAsync(CreateMessage("AfterStop"));

            releaseFirstSend.SetResult();
            await stopTask.WaitAsync(TimeSpan.FromSeconds(5));
        }

        deliveredSubjects.Should().Equal("Msg-1", "Msg-2", "Msg-3", "Msg-4");
    }

    [Fact]
    public async Task StopAsync_AbortsRetryBackoffAndSkipsRetriesWhileDrainingRemainingMessages()
    {
        var backoffStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var attempts = new ConcurrentDictionary<string, int>();
        var delivered = new ConcurrentQueue<string>();

        var transport = new DelegateEmailTransport((msg, _) =>
        {
            attempts.AddOrUpdate(msg.Subject, 1, (_, count) => count + 1);
            if (msg.Subject is "FailsBeforeShutdown" or "FailsDuringShutdown")
            {
                throw new TimeoutException("Simulated SMTP timeout");
            }

            delivered.Enqueue(msg.Subject);
            return Task.CompletedTask;
        });

        var (service, queue, provider) = CreateService(
            transport,
            new EmailOptions
            {
                MaxRetryAttempts = 5,
                InitialRetryDelay = TimeSpan.FromSeconds(30),
                ShutdownDrainTimeout = TimeSpan.FromSeconds(5)
            },
            async (_, ct) =>
            {
                backoffStarted.TrySetResult();
                await Task.Delay(Timeout.Infinite, ct);
            });

        using (provider)
        {
            await service.StartAsync(CancellationToken.None);
            await queue.SendAsync(CreateMessage("FailsBeforeShutdown"));
            await backoffStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));

            await queue.SendAsync(CreateMessage("FailsDuringShutdown"));
            await queue.SendAsync(CreateMessage("DrainedSuccess"));

            await service.StopAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5));
        }

        attempts["FailsBeforeShutdown"].Should().Be(1);
        attempts["FailsDuringShutdown"].Should().Be(1);
        attempts["DrainedSuccess"].Should().Be(1);
        delivered.Should().ContainSingle().Which.Should().Be("DrainedSuccess");
    }

    [Fact]
    public async Task StopAsync_RespectsBoundedShutdownDrainTimeout_WhenTransportHangs()
    {
        var sendStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var sendCancelled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var transport = new DelegateEmailTransport(async (_, ct) =>
        {
            sendStarted.TrySetResult();
            try
            {
                await Task.Delay(Timeout.Infinite, ct);
            }
            catch (OperationCanceledException)
            {
                sendCancelled.TrySetResult();
                throw;
            }
        });

        var (service, queue, provider) = CreateService(
            transport,
            new EmailOptions { ShutdownDrainTimeout = TimeSpan.FromMilliseconds(80) });

        using (provider)
        {
            await service.StartAsync(CancellationToken.None);
            await queue.SendAsync(CreateMessage("HungMessage"));
            await sendStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));

            await service.StopAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5));
        }

        await sendCancelled.Task.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Theory]
    [MemberData(nameof(TransientClassificationCases))]
    public void IsTransientFailure_ClassifiesExceptionsCorrectly(Exception exception, bool expectedTransient)
    {
        EmailBackgroundService.IsTransientFailure(exception).Should().Be(expectedTransient);
    }

    public static IEnumerable<object[]> TransientClassificationCases()
    {
        yield return
        [
            new SmtpCommandException(SmtpErrorCode.UnexpectedStatusCode, SmtpStatusCode.ServiceNotAvailable, "421"),
            true
        ];
        yield return
        [
            new SmtpCommandException(SmtpErrorCode.RecipientNotAccepted, SmtpStatusCode.MailboxBusy, "450"),
            true
        ];
        yield return
        [
            new SmtpCommandException(SmtpErrorCode.UnexpectedStatusCode, SmtpStatusCode.ErrorInProcessing, "451"),
            true
        ];
        yield return
        [
            new SmtpCommandException(SmtpErrorCode.RecipientNotAccepted, SmtpStatusCode.MailboxUnavailable, "550"),
            false
        ];
        yield return
        [
            new SmtpCommandException(SmtpErrorCode.UnexpectedStatusCode, SmtpStatusCode.AuthenticationInvalidCredentials, "535"),
            false
        ];
        yield return
        [
            new SmtpProtocolException("Unexpected disconnect", ProtocolErrorType.UnexpectedDisconnect),
            true
        ];
        yield return
        [
            new SmtpProtocolException("Response too large", ProtocolErrorType.ResponseTooLarge),
            false
        ];
        yield return [new IOException("Broken pipe"), true];
        yield return [new SocketException((int)SocketError.ConnectionRefused), true];
        yield return [new TimeoutException("Timed out"), true];
        yield return [new TaskCanceledException("Timed out", new TimeoutException()), true];
        yield return [new OperationCanceledException(), false];
        yield return [new InvalidOperationException("Missing SmtpHost"), false];
        yield return [new ArgumentException("Invalid argument"), false];
        yield return [new FormatException("Invalid email"), false];
        yield return [new ParseException("Invalid mailbox", 0, 0), false];
        yield return [new AuthenticationException("Auth failed"), false];
        yield return [new AggregateException(new IOException("Transient inner")), true];
        yield return [new WrappedTransportException(new SocketException((int)SocketError.HostNotFound)), true];
    }

    private sealed class WrappedTransportException(Exception innerException)
        : Exception("Wrapped transport error", innerException);

    private sealed class DelegateEmailTransport(Func<EmailMessage, CancellationToken, Task> handler) : IEmailTransport
    {
        public Task SendAsync(EmailMessage message, CancellationToken cancellationToken = default) =>
            handler(message, cancellationToken);
    }
}
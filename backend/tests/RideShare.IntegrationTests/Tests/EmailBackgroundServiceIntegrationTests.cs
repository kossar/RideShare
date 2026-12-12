using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using MailKit.Net.Smtp;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using RideShare.Application.DTOs.Identity;
using RideShare.Application.Interfaces;
using RideShare.Infrastructure.Services;
using RideShare.IntegrationTests.Factories;
using Xunit;

namespace RideShare.IntegrationTests.Tests;

public class EmailBackgroundServiceIntegrationTests : IClassFixture<RideShareWebApplicationFactory>
{
    private readonly RideShareWebApplicationFactory _factory;

    public EmailBackgroundServiceIntegrationTests(RideShareWebApplicationFactory factory)
    {
        _factory = factory;
    }

    private sealed class FlakyPasswordResetEmailTransport : IEmailTransport
    {
        private int _resetAttempts;
        private readonly TaskCompletionSource<EmailMessage> _resetDelivered =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public int ResetAttemptCount => Volatile.Read(ref _resetAttempts);

        public Task<EmailMessage> WaitForResetEmailAsync(TimeSpan timeout) =>
            _resetDelivered.Task.WaitAsync(timeout);

        public Task SendAsync(EmailMessage message, CancellationToken cancellationToken = default)
        {
            if (message.Subject.Contains("Reset", StringComparison.OrdinalIgnoreCase))
            {
                var attempt = Interlocked.Increment(ref _resetAttempts);
                if (attempt <= 2)
                {
                    throw new SmtpCommandException(
                        SmtpErrorCode.UnexpectedStatusCode,
                        SmtpStatusCode.ServiceNotAvailable,
                        "421 Temporary SMTP failure");
                }

                _resetDelivered.TrySetResult(message);
            }

            return Task.CompletedTask;
        }
    }

    private sealed class DrainRecordingEmailTransport : IEmailTransport
    {
        private readonly TaskCompletionSource _firstEntered =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _releaseFirst =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public ConcurrentQueue<EmailMessage> Delivered { get; } = new();

        public Task WaitForFirstMessageInFlightAsync(TimeSpan timeout) =>
            _firstEntered.Task.WaitAsync(timeout);

        public void ReleaseFirstMessage() => _releaseFirst.TrySetResult();

        public async Task SendAsync(EmailMessage message, CancellationToken cancellationToken = default)
        {
            if (message.Subject == "InFlight")
            {
                _firstEntered.TrySetResult();
                await _releaseFirst.Task.WaitAsync(cancellationToken);
            }

            Delivered.Enqueue(message);
        }
    }

    [Fact]
    public async Task ForgotPasswordEmail_RetriesTransientSmtpErrors_AndDelivers()
    {
        var transport = new FlakyPasswordResetEmailTransport();
        using var factory = _factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Email:MaxRetryAttempts", "3");
            builder.UseSetting("Email:InitialRetryDelay", "00:00:00.010");
            builder.UseSetting("Email:MaxRetryDelay", "00:00:00.050");
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IEmailTransport>();
                services.AddSingleton<IEmailTransport>(transport);
            });
        });

        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var email = $"email_retry_{Guid.NewGuid():N}@rideshare.ee";
        var regResponse = await client.PostAsJsonAsync("api/v1/Account/Register", new Register
        {
            Email = email,
            Password = "Password1!",
            PasswordConfirmation = "Password1!",
            FirstName = "Retry",
            LastName = "User"
        });
        regResponse.StatusCode.Should().Be(HttpStatusCode.OK);

        var forgotResponse = await client.PostAsJsonAsync("api/v1/Account/ForgotPassword", new ForgotPasswordRequest
        {
            Email = email
        });
        forgotResponse.StatusCode.Should().Be(HttpStatusCode.OK);

        var delivered = await transport.WaitForResetEmailAsync(TimeSpan.FromSeconds(5));
        delivered.ToEmail.Should().Be(email);
        transport.ResetAttemptCount.Should().Be(3);
    }

    [Fact]
    public async Task HostShutdown_DrainsBufferedEmailsThroughEmailBackgroundService()
    {
        var transport = new DrainRecordingEmailTransport();
        using var factory = _factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Email:ShutdownDrainTimeout", "00:00:05");
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IEmailTransport>();
                services.AddSingleton<IEmailTransport>(transport);
            });
        });

        using var _ = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var emailSender = factory.Services.GetRequiredService<IEmailSender>();

        await emailSender.SendAsync(new EmailMessage("a@rideshare.ee", "A", "InFlight", "Body 1"));
        await transport.WaitForFirstMessageInFlightAsync(TimeSpan.FromSeconds(5));

        await emailSender.SendAsync(new EmailMessage("b@rideshare.ee", "B", "Buffered-1", "Body 2"));
        await emailSender.SendAsync(new EmailMessage("c@rideshare.ee", "C", "Buffered-2", "Body 3"));

        var host = factory.Services.GetRequiredService<IHost>();
        var stopTask = host.StopAsync();
        transport.ReleaseFirstMessage();
        await stopTask.WaitAsync(TimeSpan.FromSeconds(5));

        transport.Delivered.Select(m => m.Subject).Should().Equal("InFlight", "Buffered-1", "Buffered-2");
    }
}
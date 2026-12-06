using Microsoft.Extensions.Logging;
using RideShare.Application.Interfaces;

namespace RideShare.Infrastructure.Services;

public class LoggingEmailSender : IEmailSender, IEmailTransport
{
    private readonly ILogger<LoggingEmailSender> _logger;

    public LoggingEmailSender(ILogger<LoggingEmailSender> logger)
    {
        _logger = logger;
    }

    public Task SendAsync(EmailMessage message, CancellationToken cancellationToken = default)
    {
        _logger.LogInformation(
            "Email notification dispatched (console/no-op sender): Subject={Subject}",
            message.Subject);
        return Task.CompletedTask;
    }
}
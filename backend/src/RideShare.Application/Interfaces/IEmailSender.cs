namespace RideShare.Application.Interfaces;

public sealed record EmailMessage(
    string ToEmail,
    string ToName,
    string Subject,
    string Body);

public interface IEmailSender
{
    Task SendAsync(EmailMessage message, CancellationToken cancellationToken = default);
}
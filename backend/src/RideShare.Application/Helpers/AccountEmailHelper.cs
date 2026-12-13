using Microsoft.Extensions.Logging;
using RideShare.Application.Interfaces;

namespace RideShare.Application.Helpers;

internal static class AccountEmailHelper
{
    public static async Task SendVerificationEmailAsync(
        IIdentityAccountGateway identityGateway,
        IFrontendUrlProvider frontendUrlProvider,
        IEmailSender emailSender,
        ILogger logger,
        AccountUserInfo user,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(user.Email))
        {
            return;
        }

        var token = await identityGateway.GenerateEmailConfirmationTokenAsync(user.Id, cancellationToken);
        if (string.IsNullOrEmpty(token))
        {
            return;
        }

        var confirmUrl = frontendUrlProvider.BuildUrl("/identity/confirm-email", ("email", user.Email), ("token", token));
        var recipientName = GetRecipientName(user);

        var emailMessage = new EmailMessage(
            user.Email,
            recipientName,
            "Confirm your Tahan Küüti email address",
            $"Hello {recipientName},\n\nWelcome to Tahan Küüti! Please confirm your email address by opening the link below:\n{confirmUrl}\n\nIf you did not create this account, you can safely ignore this email.");

        await emailSender.SendAsync(emailMessage, cancellationToken);
        logger.LogInformation("Email confirmation link queued for user {UserId}", user.Id);
    }

    public static async Task SendPasswordResetEmailAsync(
        IIdentityAccountGateway identityGateway,
        IFrontendUrlProvider frontendUrlProvider,
        IEmailSender emailSender,
        ILogger logger,
        AccountUserInfo user,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(user.Email))
        {
            return;
        }

        var token = await identityGateway.GeneratePasswordResetTokenAsync(user.Id, cancellationToken);
        if (string.IsNullOrEmpty(token))
        {
            return;
        }

        var resetUrl = frontendUrlProvider.BuildUrl("/identity/reset-password", ("email", user.Email), ("token", token));
        var recipientName = GetRecipientName(user);

        var emailMessage = new EmailMessage(
            user.Email,
            recipientName,
            "Reset your Tahan Küüti password",
            $"Hello {recipientName},\n\nWe received a request to reset your password. Use the link below to choose a new password:\n{resetUrl}\n\nIf you did not request a password reset, you can safely ignore this email.");

        await emailSender.SendAsync(emailMessage, cancellationToken);
        logger.LogInformation("Password reset email queued for user {UserId}", user.Id);
    }

    private static string GetRecipientName(AccountUserInfo user)
    {
        var recipientName = $"{user.FirstName} {user.LastName}".Trim();
        return string.IsNullOrWhiteSpace(recipientName) ? user.Email : recipientName;
    }
}
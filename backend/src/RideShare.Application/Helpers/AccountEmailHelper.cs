using Microsoft.Extensions.Logging;
using RideShare.Application.Common;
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
        var (subject, body) = RenderVerificationEmail(recipientName, confirmUrl, user.PreferredLocale);

        var emailMessage = new EmailMessage(
            user.Email,
            recipientName,
            subject,
            body);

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
        var (subject, body) = RenderPasswordResetEmail(recipientName, resetUrl, user.PreferredLocale);

        var emailMessage = new EmailMessage(
            user.Email,
            recipientName,
            subject,
            body);

        await emailSender.SendAsync(emailMessage, cancellationToken);
        logger.LogInformation("Password reset email queued for user {UserId}", user.Id);
    }

    internal static (string Subject, string Body) RenderVerificationEmail(
        string recipientName,
        string confirmUrl,
        string? locale)
    {
        return SupportedLocales.ResolveEffectiveLocale(locale) switch
        {
            SupportedLocales.Estonian => (
                "Kinnita oma Tahan Küüti e-posti aadress",
                $"Tere, {recipientName}!\n\nTere tulemast Tahan Küüti platvormile! Palun kinnita oma e-posti aadress, avades alloleva lingi:\n{confirmUrl}\n\nKui sa seda kontot ei loonud, võid selle kirja rahulikult ignoreerida."),
            SupportedLocales.Ukrainian => (
                "Підтвердіть вашу електронну адресу в Tahan Küüti",
                $"Вітаємо, {recipientName}!\n\nЛаскаво просимо до Tahan Küüti! Будь ласка, підтвердіть вашу електронну адресу, перейшовши за посиланням нижче:\n{confirmUrl}\n\nЯкщо ви не створювали цей обліковий запис, просто проігноруйте цей лист."),
            SupportedLocales.Russian => (
                "Подтвердите ваш адрес электронной почты в Tahan Küüti",
                $"Здравствуйте, {recipientName}!\n\nДобро пожаловать в Tahan Küüti! Пожалуйста, подтвердите ваш адрес электронной почты, перейдя по ссылке ниже:\n{confirmUrl}\n\nЕсли вы не создавали этот аккаунт, просто проигнорируйте это письмо."),
            _ => (
                "Confirm your Tahan Küüti email address",
                $"Hello {recipientName},\n\nWelcome to Tahan Küüti! Please confirm your email address by opening the link below:\n{confirmUrl}\n\nIf you did not create this account, you can safely ignore this email.")
        };
    }

    internal static (string Subject, string Body) RenderPasswordResetEmail(
        string recipientName,
        string resetUrl,
        string? locale)
    {
        return SupportedLocales.ResolveEffectiveLocale(locale) switch
        {
            SupportedLocales.Estonian => (
                "Lähtesta oma Tahan Küüti parool",
                $"Tere, {recipientName}!\n\nSaime taotluse sinu parooli lähtestamiseks. Uue parooli määramiseks ava allolev link:\n{resetUrl}\n\nKui sa ei taotlenud parooli lähtestamist, võid selle kirja rahulikult ignoreerida."),
            SupportedLocales.Ukrainian => (
                "Скиньте ваш пароль у Tahan Küüti",
                $"Вітаємо, {recipientName}!\n\nМи отримали запит на скидання вашого пароля. Скористайтеся посиланням нижче, щоб встановити новий пароль:\n{resetUrl}\n\nЯкщо ви не надсилали запит на скидання пароля, просто проігноруйте цей лист."),
            SupportedLocales.Russian => (
                "Сбросьте ваш пароль в Tahan Küüti",
                $"Здравствуйте, {recipientName}!\n\nМы получили запрос на сброс вашего пароля. Перейдите по ссылке ниже, чтобы задать новый пароль:\n{resetUrl}\n\nЕсли вы не запрашивали сброс пароля, просто проигнорируйте это письмо."),
            _ => (
                "Reset your Tahan Küüti password",
                $"Hello {recipientName},\n\nWe received a request to reset your password. Use the link below to choose a new password:\n{resetUrl}\n\nIf you did not request a password reset, you can safely ignore this email.")
        };
    }

    private static string GetRecipientName(AccountUserInfo user)
    {
        var recipientName = $"{user.FirstName} {user.LastName}".Trim();
        return string.IsNullOrWhiteSpace(recipientName) ? user.Email : recipientName;
    }
}
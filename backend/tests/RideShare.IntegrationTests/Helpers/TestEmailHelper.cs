using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using RideShare.Infrastructure.Persistence;

namespace RideShare.IntegrationTests.Helpers;

public static class TestEmailHelper
{
    public static Task ConfirmUserEmailAsync(
        this WebApplicationFactory<Program> factory,
        string email,
        CancellationToken cancellationToken = default) =>
        factory.Services.ConfirmUserEmailAsync(email, cancellationToken);

    public static async Task ConfirmUserEmailAsync(
        this IServiceProvider services,
        string email,
        CancellationToken cancellationToken = default)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var user = await db.Users.SingleAsync(u => u.Email == email, cancellationToken);
        if (!user.EmailConfirmed)
        {
            user.EmailConfirmed = true;
            await db.SaveChangesAsync(cancellationToken);
        }
    }
}
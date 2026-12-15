using RideShare.Domain.Enums;

namespace RideShare.Application.Interfaces;

public sealed record PublicUserBasicInfo(
    Guid Id,
    string FirstName,
    DateTime CreatedAt,
    bool EmailConfirmed,
    string? AvatarUrl = null,
    string? Bio = null,
    EChattiness? Chattiness = null,
    EMusicPreference? MusicPreference = null,
    IReadOnlyList<string>? SpokenLanguages = null);

public interface IUserRepository
{
    Task<PublicUserBasicInfo?> GetPublicProfileInfoAsync(
        Guid userId,
        CancellationToken cancellationToken = default);

    Task<bool> IsActiveAsync(
        Guid userId,
        CancellationToken cancellationToken = default);

    Task<bool> IsEmailConfirmedAsync(
        Guid userId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(true);

    Task<DateTime?> GetNoShowCooldownUntilAsync(
        Guid userId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult<DateTime?>(null);

    Task SetNoShowCooldownUntilAsync(
        Guid userId,
        DateTime? cooldownUntilUtc,
        CancellationToken cancellationToken = default) =>
        Task.CompletedTask;

    Task LockUsersForUpdateAsync(
        IReadOnlyCollection<Guid> userIds,
        CancellationToken cancellationToken = default) =>
        Task.CompletedTask;
}
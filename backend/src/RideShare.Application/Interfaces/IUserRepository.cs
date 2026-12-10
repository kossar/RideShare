namespace RideShare.Application.Interfaces;

public sealed record PublicUserBasicInfo(
    Guid Id,
    string FirstName,
    DateTime CreatedAt,
    bool EmailConfirmed);

public interface IUserRepository
{
    Task<PublicUserBasicInfo?> GetPublicProfileInfoAsync(
        Guid userId,
        CancellationToken cancellationToken = default);
}
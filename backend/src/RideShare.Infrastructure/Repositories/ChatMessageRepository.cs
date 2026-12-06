using Microsoft.EntityFrameworkCore;
using RideShare.Application.DTOs.Transport;
using RideShare.Application.Interfaces;
using RideShare.Domain.Entities;
using RideShare.Infrastructure.Persistence;

namespace RideShare.Infrastructure.Repositories;

public class ChatMessageRepository : BaseRepository<ChatMessage>, IChatMessageRepository
{
    public ChatMessageRepository(AppDbContext dbContext) : base(dbContext)
    {
    }

    public async Task<IReadOnlyList<ChatMessageModel>> GetForTransportAsync(
        Guid transportId,
        Guid viewerUserId,
        int limit,
        CancellationToken cancellationToken = default)
    {
        var latestDescending = await ReadOnlyQueryable
            .Where(m => m.TransportId == transportId)
            .OrderByDescending(m => m.CreatedAt)
            .ThenByDescending(m => m.Id)
            .Take(limit)
            .Select(m => new ChatMessageModel
            {
                Id = m.Id,
                TransportId = m.TransportId,
                SenderId = m.SenderId,
                SenderName = m.Sender != null
                    ? (m.Sender.FirstName + " " + m.Sender.LastName).Trim()
                    : string.Empty,
                Content = m.Content,
                CreatedAt = m.CreatedAt,
                ReadAt = m.ReadAt,
                IsOwnMessage = m.SenderId == viewerUserId
            })
            .ToListAsync(cancellationToken);

        latestDescending.Reverse();
        return latestDescending;
    }

    public Task<ChatMessageModel?> GetDtoByIdAsync(
        Guid messageId,
        Guid viewerUserId,
        CancellationToken cancellationToken = default)
    {
        return ReadOnlyQueryable
            .Where(m => m.Id == messageId)
            .Select(m => new ChatMessageModel
            {
                Id = m.Id,
                TransportId = m.TransportId,
                SenderId = m.SenderId,
                SenderName = m.Sender != null
                    ? (m.Sender.FirstName + " " + m.Sender.LastName).Trim()
                    : string.Empty,
                Content = m.Content,
                CreatedAt = m.CreatedAt,
                ReadAt = m.ReadAt,
                IsOwnMessage = m.SenderId == viewerUserId
            })
            .FirstOrDefaultAsync(cancellationToken);
    }

    public async Task<int> MarkIncomingAsReadAsync(
        Guid transportId,
        Guid readerUserId,
        DateTime readAtUtc,
        CancellationToken cancellationToken = default)
    {
        if (DbContext.Database.IsRelational())
        {
            return await DbSet
                .Where(m => !m.IsDeleted
                            && m.TransportId == transportId
                            && m.SenderId != readerUserId
                            && m.ReadAt == null)
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(m => m.ReadAt, readAtUtc)
                        .SetProperty(m => m.ModifiedAt, readAtUtc),
                    cancellationToken);
        }

        var unread = await Queryable
            .Where(m => m.TransportId == transportId
                        && m.SenderId != readerUserId
                        && m.ReadAt == null)
            .ToListAsync(cancellationToken);

        if (unread.Count == 0)
        {
            return 0;
        }

        foreach (var message in unread)
        {
            message.ReadAt = readAtUtc;
        }

        return unread.Count;
    }
}
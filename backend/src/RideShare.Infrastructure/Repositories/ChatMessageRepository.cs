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

    public async Task<ChatMessagesResponse?> GetForTransportAsync(
        Guid transportId,
        Guid viewerUserId,
        int limit,
        Guid? before = null,
        Guid? after = null,
        CancellationToken cancellationToken = default)
    {
        if (before.HasValue)
        {
            return await GetBeforeCursorAsync(transportId, viewerUserId, limit, before.Value, cancellationToken);
        }

        if (after.HasValue)
        {
            return await GetAfterCursorAsync(transportId, viewerUserId, limit, after.Value, cancellationToken);
        }

        var latestDescending = await ProjectToModel(
                ReadOnlyQueryable
                    .Where(m => m.TransportId == transportId)
                    .OrderByDescending(m => m.CreatedAt)
                    .ThenByDescending(m => m.Id)
                    .Take(limit + 1),
                viewerUserId)
            .ToListAsync(cancellationToken);

        var hasMore = latestDescending.Count > limit;
        if (hasMore)
        {
            latestDescending.RemoveAt(latestDescending.Count - 1);
        }

        latestDescending.Reverse();
        return BuildResponse(latestDescending, hasMore);
    }

    private async Task<ChatMessagesResponse?> GetBeforeCursorAsync(
        Guid transportId,
        Guid viewerUserId,
        int limit,
        Guid beforeId,
        CancellationToken cancellationToken)
    {
        var anchor = await ReadOnlyQueryable
            .Where(m => m.TransportId == transportId && m.Id == beforeId)
            .Select(m => new { m.Id, m.CreatedAt })
            .FirstOrDefaultAsync(cancellationToken);

        if (anchor == null)
        {
            return null;
        }

        // Resolve exact-timestamp ties in the same deterministic SQL order (Id DESC)
        // so PostgreSQL and EF InMemory stay consistent without Guid.CompareTo translation.
        var sameTimestampDescending = await ProjectToModel(
                ReadOnlyQueryable
                    .Where(m => m.TransportId == transportId && m.CreatedAt == anchor.CreatedAt)
                    .OrderByDescending(m => m.Id),
                viewerUserId)
            .ToListAsync(cancellationToken);

        var anchorIndex = sameTimestampDescending.FindIndex(m => m.Id == anchor.Id);
        if (anchorIndex < 0)
        {
            return null;
        }

        var descending = sameTimestampDescending
            .Skip(anchorIndex + 1)
            .Take(limit + 1)
            .ToList();

        if (descending.Count < limit + 1)
        {
            var remaining = (limit + 1) - descending.Count;
            var older = await ProjectToModel(
                    ReadOnlyQueryable
                        .Where(m => m.TransportId == transportId && m.CreatedAt < anchor.CreatedAt)
                        .OrderByDescending(m => m.CreatedAt)
                        .ThenByDescending(m => m.Id)
                        .Take(remaining),
                    viewerUserId)
                .ToListAsync(cancellationToken);

            descending.AddRange(older);
        }

        var hasMore = descending.Count > limit;
        if (hasMore)
        {
            descending.RemoveRange(limit, descending.Count - limit);
        }

        descending.Reverse();
        return BuildResponse(descending, hasMore);
    }

    private async Task<ChatMessagesResponse?> GetAfterCursorAsync(
        Guid transportId,
        Guid viewerUserId,
        int limit,
        Guid afterId,
        CancellationToken cancellationToken)
    {
        var anchor = await ReadOnlyQueryable
            .Where(m => m.TransportId == transportId && m.Id == afterId)
            .Select(m => new { m.Id, m.CreatedAt })
            .FirstOrDefaultAsync(cancellationToken);

        if (anchor == null)
        {
            return null;
        }

        var sameTimestampAscending = await ProjectToModel(
                ReadOnlyQueryable
                    .Where(m => m.TransportId == transportId && m.CreatedAt == anchor.CreatedAt)
                    .OrderBy(m => m.Id),
                viewerUserId)
            .ToListAsync(cancellationToken);

        var anchorIndex = sameTimestampAscending.FindIndex(m => m.Id == anchor.Id);
        if (anchorIndex < 0)
        {
            return null;
        }

        var ascending = sameTimestampAscending
            .Skip(anchorIndex + 1)
            .Take(limit + 1)
            .ToList();

        if (ascending.Count < limit + 1)
        {
            var remaining = (limit + 1) - ascending.Count;
            var newer = await ProjectToModel(
                    ReadOnlyQueryable
                        .Where(m => m.TransportId == transportId && m.CreatedAt > anchor.CreatedAt)
                        .OrderBy(m => m.CreatedAt)
                        .ThenBy(m => m.Id)
                        .Take(remaining),
                    viewerUserId)
                .ToListAsync(cancellationToken);

            ascending.AddRange(newer);
        }

        var hasMore = ascending.Count > limit;
        if (hasMore)
        {
            ascending.RemoveRange(limit, ascending.Count - limit);
        }

        return BuildResponse(ascending, hasMore);
    }

    public Task<ChatMessageModel?> GetDtoByIdAsync(
        Guid messageId,
        Guid viewerUserId,
        CancellationToken cancellationToken = default)
    {
        return ProjectToModel(ReadOnlyQueryable.Where(m => m.Id == messageId), viewerUserId)
            .FirstOrDefaultAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<ChatMessageModel>> GetDtosByIdsAsync(
        IReadOnlyCollection<Guid> messageIds,
        Guid viewerUserId,
        CancellationToken cancellationToken = default)
    {
        if (messageIds.Count == 0)
        {
            return Array.Empty<ChatMessageModel>();
        }

        return await ProjectToModel(
                ReadOnlyQueryable
                    .Where(m => messageIds.Contains(m.Id))
                    .OrderBy(m => m.CreatedAt)
                    .ThenBy(m => m.Id),
                viewerUserId)
            .ToListAsync(cancellationToken);
    }

    private static IQueryable<ChatMessageModel> ProjectToModel(IQueryable<ChatMessage> query, Guid viewerUserId) =>
        query.Select(m => new ChatMessageModel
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
        });

    private static ChatMessagesResponse BuildResponse(List<ChatMessageModel> items, bool hasMore) => new()
    {
        Items = items,
        HasMore = hasMore,
        OldestMessageId = items.Count > 0 ? items[0].Id : null,
        NewestMessageId = items.Count > 0 ? items[^1].Id : null
    };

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
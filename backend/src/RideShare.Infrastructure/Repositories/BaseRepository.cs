using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using RideShare.Domain.Common;
using RideShare.Domain.Entities;
using RideShare.Infrastructure.Persistence;

namespace RideShare.Infrastructure.Repositories;

public abstract class BaseRepository<TEntity> where TEntity : DomainEntity
{
    protected BaseRepository(AppDbContext dbContext)
    {
        DbContext = dbContext;
        DbSet = dbContext.Set<TEntity>();
    }

    protected AppDbContext DbContext { get; }

    protected DbSet<TEntity> DbSet { get; }

    protected IQueryable<TEntity> Queryable => DbSet.Where(e => !e.IsDeleted);

    protected IQueryable<TEntity> ReadOnlyQueryable => DbSet.AsNoTracking().Where(e => !e.IsDeleted);

    protected IQueryable<TOther> QueryableFor<TOther>() where TOther : DomainEntity =>
        DbContext.Set<TOther>().Where(e => !e.IsDeleted);

    protected IQueryable<TOther> ReadOnlyQueryableFor<TOther>() where TOther : DomainEntity =>
        DbContext.Set<TOther>().AsNoTracking().Where(e => !e.IsDeleted);

    public TEntity Add(TEntity entity) => DbSet.Add(entity).Entity;

    public void Update(TEntity entity) => DbSet.Update(entity);

    public void Remove(TEntity entity)
    {
        var entry = DbContext.Entry(entity);
        if (entry.State == EntityState.Added)
        {
            DbSet.Remove(entity);
            return;
        }

        if (entry.State == EntityState.Detached)
        {
            DbSet.Attach(entity);
        }

        entity.SoftDelete(DateTime.UtcNow);
    }

    public void RemoveRange(IEnumerable<TEntity> entities)
    {
        foreach (var entity in entities)
        {
            Remove(entity);
        }
    }

    /// <summary>
    /// Refreshes a reference navigation after a row lock and scalar reload,
    /// handling both in-place edits on the referenced entity and FK reassignment to a new row.
    /// Callers must capture <c>Reference(...).IsLoaded</c> before calling <c>Entry.ReloadAsync</c>,
    /// because EF Core may reset <c>IsLoaded</c> when a foreign key value changes during scalar reload.
    /// </summary>
    protected async Task ReloadReferenceAsync<TProperty>(
        TEntity entity,
        Expression<Func<TEntity, TProperty?>> navigationExpression,
        Func<TEntity, Guid> getForeignKeyId,
        CancellationToken cancellationToken)
        where TProperty : DomainEntity
    {
        var reference = DbContext.Entry(entity).Reference(navigationExpression);
        var targetId = getForeignKeyId(entity);
        if (targetId == Guid.Empty)
        {
            reference.CurrentValue = null;
            reference.IsLoaded = true;
            return;
        }

        var current = reference.CurrentValue;
        if (current != null && current.Id == targetId)
        {
            var currentEntry = DbContext.Entry(current);
            if (currentEntry.State != EntityState.Detached)
            {
                await ReloadTrackedEntityAsync(current, cancellationToken);
                reference.IsLoaded = true;
                return;
            }
        }

        var fresh = await DbContext.Set<TProperty>()
            .FirstOrDefaultAsync(e => e.Id == targetId, cancellationToken);
        if (fresh != null)
        {
            var freshEntry = DbContext.Entry(fresh);
            if (freshEntry.State != EntityState.Detached)
            {
                await ReloadTrackedEntityAsync(fresh, cancellationToken);
            }
        }

        reference.CurrentValue = fresh;
        reference.IsLoaded = true;
    }

    /// <summary>
    /// Reloads a tracked entity's scalar properties and refreshes table-split owned navigations
    /// (such as <see cref="Location.Coordinates"/>), which EF Core's <c>EntityEntry.ReloadAsync</c> omits.
    /// </summary>
    protected async Task ReloadTrackedEntityAsync<TTarget>(
        TTarget entity,
        CancellationToken cancellationToken)
        where TTarget : DomainEntity
    {
        var entry = DbContext.Entry(entity);
        await entry.ReloadAsync(cancellationToken);

        if (entry.State == EntityState.Detached)
        {
            return;
        }

        if (entity is Location location)
        {
            await ReloadLocationCoordinatesAsync(location, cancellationToken);
        }
    }

    private async Task ReloadLocationCoordinatesAsync(
        Location location,
        CancellationToken cancellationToken)
    {
        var dbCoordinates = await DbContext.Set<Location>()
            .AsNoTracking()
            .Where(l => l.Id == location.Id)
            .Select(l => l.Coordinates)
            .FirstOrDefaultAsync(cancellationToken);

        var locationEntry = DbContext.Entry(location);
        var coordsReference = locationEntry.Reference(l => l.Coordinates);
        var existingOwnedEntry = coordsReference.TargetEntry;

        if (existingOwnedEntry != null && existingOwnedEntry.State != EntityState.Detached)
        {
            existingOwnedEntry.State = EntityState.Detached;
        }

        coordsReference.CurrentValue = dbCoordinates;
        coordsReference.IsLoaded = true;

        if (dbCoordinates != null)
        {
            DbContext.ChangeTracker.DetectChanges();
            var ownedEntry = coordsReference.TargetEntry;
            if (ownedEntry != null)
            {
                ownedEntry.CurrentValues.SetValues(dbCoordinates);
                ownedEntry.OriginalValues.SetValues(dbCoordinates);
                ownedEntry.State = EntityState.Unchanged;
            }
        }

        locationEntry.State = EntityState.Unchanged;
    }
}
using Microsoft.EntityFrameworkCore;
using RideShare.Domain.Common;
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

        entity.IsDeleted = true;
        entity.DeletedAt = DateTime.UtcNow;
    }

    public void RemoveRange(IEnumerable<TEntity> entities)
    {
        foreach (var entity in entities)
        {
            Remove(entity);
        }
    }
}
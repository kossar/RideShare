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

    public void Remove(TEntity entity) => DbSet.Remove(entity);

    public void RemoveRange(IEnumerable<TEntity> entities) => DbSet.RemoveRange(entities);
}
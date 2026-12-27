using DeveloperOnboarding.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace DeveloperOnboarding.Api.Repositories;

/// <summary>Data access used by services. All repositories in a request share one unit of work.</summary>
public interface IRepository<TEntity> where TEntity : class
{
    IQueryable<TEntity> Query();
    void Add(TEntity entity);
    void Remove(TEntity entity);
    void RemoveRange(IEnumerable<TEntity> entities);
    Task SaveAsync(CancellationToken cancellationToken = default);
}

public class EfRepository<TEntity> : IRepository<TEntity> where TEntity : class
{
    private readonly AppDbContext _db;

    public EfRepository(AppDbContext db)
    {
        _db = db;
    }

    public IQueryable<TEntity> Query() => _db.Set<TEntity>();

    public void Add(TEntity entity) => _db.Set<TEntity>().Add(entity);

    public void Remove(TEntity entity) => _db.Set<TEntity>().Remove(entity);

    public void RemoveRange(IEnumerable<TEntity> entities) => _db.Set<TEntity>().RemoveRange(entities);

    public Task SaveAsync(CancellationToken cancellationToken = default) => _db.SaveChangesAsync(cancellationToken);
}

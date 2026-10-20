using TeacherOS.Domain.Common;

namespace TeacherOS.Application.Abstractions;

/// <summary>
/// Generic repository over an aggregate root. Tenant scoping and soft-delete filtering
/// are enforced transparently by the persistence layer's global query filters, so
/// application services never need to remember to add TenantId predicates.
/// </summary>
public interface IRepository<TEntity> where TEntity : BaseEntity
{
    /// <summary>Filtered, non-tracking-agnostic queryable for building LINQ queries.</summary>
    IQueryable<TEntity> Query();
    Task<TEntity?> GetByIdAsync(Guid id, CancellationToken ct = default);
    Task AddAsync(TEntity entity, CancellationToken ct = default);
    void Remove(TEntity entity);
}

/// <summary>Commits a unit of work; audit fields are stamped by the persistence layer.</summary>
public interface IUnitOfWork
{
    Task<int> SaveChangesAsync(CancellationToken ct = default);

    /// <summary>Detaches all tracked entities, discarding pending changes. Used to recover
    /// after a failed save so a subsequent save (e.g. writing a failure status) doesn't
    /// re-flush the entities from the batch that threw.</summary>
    void DiscardChanges();

    /// <summary>Overwrites one tracked entity with its current database values (pending changes
    /// to it are lost; an Added entity whose row now exists becomes that row). Used to retry
    /// after a concurrency conflict without discarding the rest of the unit of work.</summary>
    Task ReloadAsync(BaseEntity entity, CancellationToken ct = default);
}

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
}

using Microsoft.EntityFrameworkCore;
using TeacherOS.Application.Abstractions;
using TeacherOS.Domain.Common;

namespace TeacherOS.Infrastructure.Persistence;

/// <summary>
/// EF Core implementation of the generic repository. All queries flow through the
/// context's global filters (tenant scope + soft delete).
/// </summary>
public sealed class Repository<TEntity>(AppDbContext context) : IRepository<TEntity>
    where TEntity : BaseEntity
{
    private readonly DbSet<TEntity> _set = context.Set<TEntity>();

    public IQueryable<TEntity> Query() => _set;

    public async Task<TEntity?> GetByIdAsync(Guid id, CancellationToken ct = default) =>
        // FirstOrDefault (not Find) so global query filters always apply.
        await _set.FirstOrDefaultAsync(e => e.Id == id, ct);

    public async Task AddAsync(TEntity entity, CancellationToken ct = default) =>
        await _set.AddAsync(entity, ct);

    public void Remove(TEntity entity) => _set.Remove(entity);
}

public sealed class UnitOfWork(AppDbContext context) : IUnitOfWork
{
    public Task<int> SaveChangesAsync(CancellationToken ct = default) =>
        context.SaveChangesAsync(ct);

    public void DiscardChanges() => context.ChangeTracker.Clear();

    public Task ReloadAsync(BaseEntity entity, CancellationToken ct = default) =>
        context.Entry(entity).ReloadAsync(ct);
}

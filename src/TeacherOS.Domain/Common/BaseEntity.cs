namespace TeacherOS.Domain.Common;

/// <summary>Base type for all persisted entities.</summary>
public abstract class BaseEntity
{
    public Guid Id { get; set; } = Guid.NewGuid();
}

/// <summary>Entity with standard audit columns, populated by the persistence layer.</summary>
public abstract class AuditableEntity : BaseEntity, IAuditable
{
    public DateTime CreatedAtUtc { get; set; }
    public string? CreatedBy { get; set; }
    public DateTime? UpdatedAtUtc { get; set; }
    public string? UpdatedBy { get; set; }
}

public interface IAuditable
{
    DateTime CreatedAtUtc { get; set; }
    string? CreatedBy { get; set; }
    DateTime? UpdatedAtUtc { get; set; }
    string? UpdatedBy { get; set; }
}

/// <summary>Marks an entity as owned by a tenant. A global query filter scopes all reads.</summary>
public interface ITenantOwned
{
    Guid TenantId { get; set; }
}

/// <summary>Marks an entity as soft-deletable. Deletes are converted to updates.</summary>
public interface ISoftDeletable
{
    bool IsDeleted { get; set; }
}

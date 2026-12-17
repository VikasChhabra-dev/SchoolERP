namespace SchoolERP.Domain.Common;

/// <summary>Root of every persisted entity. Ids are time-ordered UUID v7 for index locality.</summary>
public abstract class BaseEntity
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    /// <summary>Stored in UTC. Display conversion uses the school's time zone.</summary>
    public DateTime CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }
}

/// <summary>Marks rows owned by a single school. A global EF query filter enforces isolation.</summary>
public interface ITenantEntity
{
    Guid SchoolId { get; set; }
}

/// <summary>Rows that are hidden instead of removed. Never applied to financial records.</summary>
public interface ISoftDelete
{
    bool IsDeleted { get; set; }
    DateTime? DeletedAt { get; set; }
    Guid? DeletedBy { get; set; }
}

/// <summary>
/// Financial rows are append-only: the infrastructure layer rejects UPDATE of amounts and any DELETE.
/// Corrections are made with reversal entries (accounting rule 8.12).
/// </summary>
public interface IImmutableFinancialRecord { }

public abstract class TenantEntity : BaseEntity, ITenantEntity
{
    public Guid SchoolId { get; set; }
}

public abstract class SoftDeletableTenantEntity : TenantEntity, ISoftDelete
{
    public bool IsDeleted { get; set; }
    public DateTime? DeletedAt { get; set; }
    public Guid? DeletedBy { get; set; }
}

using SchoolERP.Domain.Common;
using SchoolERP.Domain.Enums;

namespace SchoolERP.Domain.Entities;

/// <summary>The tenant. Every tenant-owned table carries SchoolId and is filtered by it.</summary>
public class School : BaseEntity, ISoftDelete
{
    public string Code { get; set; } = null!;             // unique, used in subdomains / login
    public string Name { get; set; } = null!;
    public Board Board { get; set; }
    public string? AffiliationNumber { get; set; }
    public string? LogoFileId { get; set; }
    public string AddressLine1 { get; set; } = null!;
    public string? AddressLine2 { get; set; }
    public string City { get; set; } = null!;
    public string State { get; set; } = null!;
    public string PostalCode { get; set; } = null!;
    public string Phone { get; set; } = null!;
    public string Email { get; set; } = null!;
    public string? Website { get; set; }
    public string? Gstin { get; set; }
    public string TimeZone { get; set; } = "Asia/Kolkata";
    public string CurrencyCode { get; set; } = "INR";
    public string DefaultLanguage { get; set; } = "en";
    public bool IsActive { get; set; } = true;
    public bool IsDeleted { get; set; }
    public DateTime? DeletedAt { get; set; }
    public Guid? DeletedBy { get; set; }

    public ICollection<Branch> Branches { get; set; } = new List<Branch>();
}

public class Branch : SoftDeletableTenantEntity
{
    public string Code { get; set; } = null!;
    public string Name { get; set; } = null!;
    public string? Address { get; set; }
    public string? Phone { get; set; }
    public bool IsMain { get; set; }
    public bool IsActive { get; set; } = true;
}

/// <summary>Key/value settings per school (timings, receipt prefix, grading defaults...).</summary>
public class SchoolSetting : TenantEntity
{
    public string Key { get; set; } = null!;
    public string Value { get; set; } = null!;           // JSON for structured values
}

public class AcademicSession : SoftDeletableTenantEntity
{
    public string Name { get; set; } = null!;            // e.g. "2026-27"
    public DateOnly StartDate { get; set; }
    public DateOnly EndDate { get; set; }
    public bool IsCurrent { get; set; }
    public bool IsLocked { get; set; }                   // closed sessions are read-only
}

namespace SchoolERP.Application.Common;

/// <summary>
/// Scoped switch for code that runs outside an HTTP request (startup seeding, background jobs).
/// Must be set explicitly; there is no implicit "system" identity. Never set from request data.
/// </summary>
public sealed class ExecutionContextOverride
{
    public bool IsSystem { get; private set; }
    public Guid? SchoolId { get; private set; }

    /// <summary>Act as the platform (Super Admin rights, no school unless <paramref name="schoolId"/> is given).</summary>
    public void RunAsSystem(Guid? schoolId = null)
    {
        IsSystem = true;
        SchoolId = schoolId;
    }

    /// <summary>The user recorded as acting (e.g. the cashier on seeded receipts). Only honoured while running as system.</summary>
    public Guid? ActingUserId { get; private set; }

    public void ActAs(Guid? userId)
    {
        if (!IsSystem) throw new InvalidOperationException("ActAs is only for system runs (seeding, jobs).");
        ActingUserId = userId;
    }
}

using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;
using SchoolERP.Application.Common;
using SchoolERP.Domain.Common;
using SchoolERP.Domain.Entities;

namespace SchoolERP.Infrastructure.Persistence;

/// <summary>
/// Runs on every SaveChanges:
///  - stamps CreatedAt/By, UpdatedAt/By (UTC)
///  - stamps SchoolId on new tenant rows and blocks any cross-tenant write (incl. users)
///  - converts deletes of ISoftDelete rows into soft deletes
///  - forbids deleting financial records, or changing their amounts (use reversal entries)
///  - writes an AuditLog row per changed entity, with secrets masked
/// </summary>
public sealed class AuditingInterceptor(ICurrentTenant tenant, ICurrentUser user, IClock clock) : SaveChangesInterceptor
{
    // High-volume or purely technical rows that don't need an audit trail of their own.
    private static readonly HashSet<Type> NotAudited =
    [
        typeof(AuditLog), typeof(LoginHistory), typeof(RefreshToken), typeof(OtpCode),
        typeof(PaymentGatewayEvent), typeof(NotificationLog), typeof(DeviceToken)
    ];

    private static readonly HashSet<string> Masked = new(StringComparer.OrdinalIgnoreCase)
    {
        nameof(User.PasswordHash), nameof(User.SecurityStamp), nameof(RefreshToken.TokenHash), nameof(OtpCode.CodeHash),
        nameof(PaymentGatewayConfig.EncryptedSecret), nameof(PaymentGatewayConfig.EncryptedWebhookSecret),
        nameof(User.TwoFactorSecret), nameof(User.TwoFactorPendingSecret), nameof(User.TwoFactorRecoveryHashes), nameof(User.TwoFactorLastStep)
    };

    public override InterceptionResult<int> SavingChanges(DbContextEventData e, InterceptionResult<int> result)
    {
        Apply(e.Context);
        return base.SavingChanges(e, result);
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData e,
        InterceptionResult<int> result, CancellationToken ct = default)
    {
        Apply(e.Context);
        return base.SavingChangesAsync(e, result, ct);
    }

    private void Apply(DbContext? ctx)
    {
        if (ctx is null) return;
        ctx.ChangeTracker.DetectChanges();
        var now = clock.UtcNow;
        var audits = new List<AuditLog>();

        foreach (var entry in ctx.ChangeTracker.Entries<BaseEntity>().ToList())
        {
            if (entry.State is EntityState.Unchanged or EntityState.Detached) continue;

            GuardFinancial(entry);
            GuardTenant(entry);
            GuardUser(entry);

            var action = entry.State.ToString();
            switch (entry.State)
            {
                case EntityState.Added:
                    entry.Entity.CreatedAt = now;
                    entry.Entity.CreatedBy = user.UserId;
                    break;
                case EntityState.Modified:
                    entry.Entity.UpdatedAt = now;
                    entry.Entity.UpdatedBy = user.UserId;
                    entry.Property(x => x.CreatedAt).IsModified = false;
                    entry.Property(x => x.CreatedBy).IsModified = false;
                    break;
                case EntityState.Deleted when entry.Entity is ISoftDelete soft:
                    entry.State = EntityState.Modified;
                    soft.IsDeleted = true;
                    soft.DeletedAt = now;
                    soft.DeletedBy = user.UserId;
                    entry.Entity.UpdatedAt = now;
                    entry.Entity.UpdatedBy = user.UserId;
                    action = "SoftDeleted";
                    break;
            }

            if (!NotAudited.Contains(entry.Metadata.ClrType))
                audits.Add(BuildAudit(entry, action, now));
        }

        if (audits.Count > 0) ctx.Set<AuditLog>().AddRange(audits);
    }

    private AuditLog BuildAudit(EntityEntry<BaseEntity> entry, string action, DateTime now)
    {
        var changes = new Dictionary<string, object?>();
        foreach (var p in entry.Properties)
        {
            var name = p.Metadata.Name;
            if (name is nameof(BaseEntity.UpdatedAt) or nameof(BaseEntity.UpdatedBy) or nameof(BaseEntity.CreatedAt) or nameof(BaseEntity.CreatedBy))
                continue;
            if (action == "Modified" && !p.IsModified) continue;
            var value = Masked.Contains(name) ? "***" : p.CurrentValue;
            changes[name] = action == "Modified"
                ? new { from = Masked.Contains(name) ? "***" : p.OriginalValue, to = value }
                : value;
        }

        return new AuditLog
        {
            CreatedAt = now,
            CreatedBy = user.UserId,
            SchoolId = (entry.Entity as ITenantEntity)?.SchoolId ?? (entry.Entity as User)?.SchoolId ?? tenant.SchoolId,
            UserId = user.UserId,
            Action = action,
            EntityType = entry.Metadata.ClrType.Name,
            EntityId = entry.Entity.Id.ToString(),
            ChangesJson = JsonSerializer.Serialize(changes),
            IpAddress = user.IpAddress
        };
    }

    private static void GuardFinancial(EntityEntry<BaseEntity> entry)
    {
        if (entry.Entity is not IImmutableFinancialRecord) return;
        var name = entry.Metadata.ClrType.Name;

        if (entry.State == EntityState.Deleted)
            throw new DomainRuleViolationException($"{name} is a financial record and cannot be deleted. Post a reversal entry instead.");

        if (entry.State == EntityState.Modified &&
            entry.Properties.Any(p => p.IsModified && p.Metadata.ClrType == typeof(decimal)))
            throw new DomainRuleViolationException($"Amounts on {name} cannot be changed. Post a reversal or adjustment entry instead.");
    }

    private void GuardTenant(EntityEntry<BaseEntity> entry)
    {
        if (entry.Entity is not ITenantEntity t) return;
        if (user.IsSuperAdmin && tenant.SchoolId is null) return; // platform operations (school onboarding)

        var current = tenant.SchoolId
            ?? throw new DomainRuleViolationException("No school context: tenant-owned data cannot be written.");

        if (entry.State == EntityState.Added && t.SchoolId == Guid.Empty)
            t.SchoolId = current;

        if (t.SchoolId != current)
            throw new DomainRuleViolationException("Cross-school write blocked.");

        if (entry.State == EntityState.Modified && entry.Property(nameof(ITenantEntity.SchoolId)).IsModified)
            throw new DomainRuleViolationException("A record cannot be moved to another school.");
    }

    /// <summary>
    /// Users are written before a tenant exists (login bookkeeping), so the rule is: whenever a school
    /// context is present, a user row must belong to it and can never be made a platform admin.
    /// </summary>
    private void GuardUser(EntityEntry<BaseEntity> entry)
    {
        if (entry.Entity is not User u || tenant.SchoolId is not { } current) return;

        if (entry.State == EntityState.Added && u.SchoolId is null && !u.IsPlatformAdmin) u.SchoolId = current;
        if (u.SchoolId != current) throw new DomainRuleViolationException("Cross-school write blocked.");
        if (u.IsPlatformAdmin) throw new DomainRuleViolationException("Platform administrators cannot be managed from a school.");
        if (entry.State == EntityState.Modified && entry.Property(nameof(User.SchoolId)).IsModified)
            throw new DomainRuleViolationException("A user cannot be moved to another school.");
    }
}

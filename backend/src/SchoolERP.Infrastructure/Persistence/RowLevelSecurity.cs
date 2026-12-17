using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using SchoolERP.Application.Common;

namespace SchoolERP.Infrastructure.Persistence;

public sealed class RowLevelSecurityOptions
{
    /// <summary>On by default. Off only for tooling that must see every school (never in production).</summary>
    public bool Enabled { get; set; } = true;
    /// <summary>The non-superuser role the application switches to on every connection (NOBYPASSRLS).</summary>
    public string Role { get; set; } = "erp_app";
}

/// <summary>
/// Database-level tenant isolation, underneath the EF query filters. Every connection the app opens switches to the
/// <c>erp_app</c> role (which can't bypass row-level security) and records the current school in <c>app.school_id</c>.
/// PostgreSQL policies on every table with a <c>school_id</c> column then only show and accept that school's rows, so a
/// missing filter, an <c>IgnoreQueryFilters()</c> in the wrong place or a hand-written query can't read or write another school's data.
/// Requests and jobs without a school (sign-in, the platform super admin, cross-school jobs) run with <c>app.bypass_rls = on</c>.
/// </summary>
public sealed class TenantSessionInterceptor(ICurrentTenant tenant, RowLevelSecurityOptions options) : DbConnectionInterceptor
{
    private static readonly AsyncLocal<int> SuspendDepth = new();

    /// <summary>For migrations and schema maintenance, which need the owner role.</summary>
    public static IDisposable Suspend()
    {
        SuspendDepth.Value++;
        return new Resume();
    }

    private sealed class Resume : IDisposable { public void Dispose() => SuspendDepth.Value--; }

    public override void ConnectionOpened(DbConnection connection, ConnectionEndEventData eventData)
    {
        if (!Active) return;
        using var cmd = Command(connection);
        cmd.ExecuteNonQuery();
    }

    public override async Task ConnectionOpenedAsync(DbConnection connection, ConnectionEndEventData eventData, CancellationToken ct = default)
    {
        if (!Active) return;
        await using var cmd = Command(connection);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private bool Active => options.Enabled && SuspendDepth.Value == 0;

    private DbCommand Command(DbConnection connection)
    {
        var school = tenant.SchoolId;
        var cmd = connection.CreateCommand();
        // Role name is from configuration (validated identifier); school and bypass go in as parameters.
        cmd.CommandText = $"SET ROLE \"{options.Role}\"; SELECT set_config('app.school_id', @school, false), set_config('app.bypass_rls', @bypass, false);";
        var p1 = cmd.CreateParameter(); p1.ParameterName = "school"; p1.Value = school?.ToString() ?? ""; cmd.Parameters.Add(p1);
        var p2 = cmd.CreateParameter(); p2.ParameterName = "bypass"; p2.Value = school is null ? "on" : "off"; cmd.Parameters.Add(p2);
        return cmd;
    }
}

/// <summary>Creates the role, grants and policies. Idempotent; run after migrations (they may add tables).</summary>
public static class RowLevelSecuritySetup
{
    public static string Sql(string role) => $$"""
        DO $$ BEGIN
            IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = '{{role}}') THEN
                CREATE ROLE "{{role}}" NOLOGIN NOSUPERUSER NOBYPASSRLS NOCREATEDB NOCREATEROLE;
            END IF;
        EXCEPTION WHEN duplicate_object OR unique_violation THEN NULL;
        END $$;
        DO $$ BEGIN
            EXECUTE format('GRANT "{{role}}" TO %I', current_user);
        EXCEPTION WHEN others THEN NULL;   -- superusers can SET ROLE without membership
        END $$;
        GRANT USAGE ON SCHEMA public TO "{{role}}";
        GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA public TO "{{role}}";
        GRANT USAGE, SELECT ON ALL SEQUENCES IN SCHEMA public TO "{{role}}";
        SELECT erp_apply_rls();
        """;

    public static async Task ApplyAsync(AppDbContext db, RowLevelSecurityOptions options, CancellationToken ct)
    {
        if (!options.Enabled) return;
        if (!System.Text.RegularExpressions.Regex.IsMatch(options.Role, "^[a-z_][a-z0-9_]{0,62}$"))
            throw new InvalidOperationException("Database:RowLevelSecurity:Role must be a plain lower-case identifier.");
        using (TenantSessionInterceptor.Suspend())
        {
            // Serialise across instances/test databases starting at once (role creation is cluster-wide).
            var strategy = db.Database.CreateExecutionStrategy();
            await strategy.ExecuteAsync(async () =>
            {
                await using var tx = await db.Database.BeginTransactionAsync(ct);
                await db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(726354)", ct);
                await db.Database.ExecuteSqlRawAsync(RowLevelSecurityFunction.Create, ct);   // keep the policy definition current
                await db.Database.ExecuteSqlRawAsync(Sql(options.Role), ct);
                await tx.CommitAsync(ct);
            });
        }
    }
}

/// <summary>The policy function, created by the Phase 16 migration.</summary>
public static class RowLevelSecurityFunction
{
    public const string Create = """
        CREATE OR REPLACE FUNCTION erp_apply_rls() RETURNS integer LANGUAGE plpgsql AS $fn$
        DECLARE
            r record;
            n integer := 0;
            expr text;
        BEGIN
            FOR r IN
                SELECT c.table_name, c.is_nullable
                FROM information_schema.columns c
                JOIN information_schema.tables t ON t.table_schema = c.table_schema AND t.table_name = c.table_name AND t.table_type = 'BASE TABLE'
                WHERE c.table_schema = 'public' AND c.column_name = 'school_id'
            LOOP
                expr := 'current_setting(''app.bypass_rls'', true) = ''on'' OR school_id = NULLIF(current_setting(''app.school_id'', true), '''')::uuid';
                IF r.is_nullable = 'YES' THEN
                    expr := expr || ' OR school_id IS NULL';   -- platform-level rows (super admin, platform audit)
                END IF;
                EXECUTE format('ALTER TABLE %I ENABLE ROW LEVEL SECURITY', r.table_name);
                EXECUTE format('ALTER TABLE %I FORCE ROW LEVEL SECURITY', r.table_name);
                EXECUTE format('DROP POLICY IF EXISTS tenant_isolation ON %I', r.table_name);
                EXECUTE format('CREATE POLICY tenant_isolation ON %I USING (%s) WITH CHECK (%s)', r.table_name, expr, expr);
                n := n + 1;
            END LOOP;
            -- The schools table itself: a school context sees only its own row.
            IF to_regclass('public.schools') IS NOT NULL THEN
                expr := 'current_setting(''app.bypass_rls'', true) = ''on'' OR id = NULLIF(current_setting(''app.school_id'', true), '''')::uuid';
                ALTER TABLE schools ENABLE ROW LEVEL SECURITY;
                ALTER TABLE schools FORCE ROW LEVEL SECURITY;
                DROP POLICY IF EXISTS tenant_isolation ON schools;
                EXECUTE format('CREATE POLICY tenant_isolation ON schools USING (%s) WITH CHECK (%s)', expr, expr);
                n := n + 1;
            END IF;
            RETURN n;
        END
        $fn$;
        """;

    public const string Drop = "DROP FUNCTION IF EXISTS erp_apply_rls();";
}

using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using SchoolERP.Application.Common;
using SchoolERP.Application.Identity;
using SchoolERP.Domain.Enums;
using SchoolERP.Infrastructure.Persistence;

namespace SchoolERP.Tests.Integration;

/// <summary>
/// Phase 16: PostgreSQL row-level security is the second wall behind the EF query filters.
/// These tests go around EF (raw SQL, IgnoreQueryFilters) to prove the database itself refuses other schools' rows.
/// </summary>
public class RowLevelSecurityTests(ApiFactory api) : IClassFixture<ApiFactory>
{
    private static readonly System.Text.Json.JsonSerializerOptions J = ApiFactory.Json;

    private async Task<(Guid demo, Guid other)> SchoolsAsync()
    {
        using var scope = api.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<ExecutionContextOverride>().RunAsSystem();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var demo = await db.Schools.Where(s => s.Code == "DEMO").Select(s => s.Id).FirstAsync();
        var other = await db.Schools.Where(s => s.Code == "RLSB").Select(s => s.Id).FirstOrDefaultAsync();
        if (other != Guid.Empty) return (demo, other);

        var sa = await api.ClientForAsync(null, ApiFactory.SuperAdminEmail, ApiFactory.SuperAdminPassword);
        var res = await sa.PostAsJsonAsync("/api/v1/schools", new CreateSchoolRequest("RLSB", "Second School", Board.CBSE, "Sector 5", null,
            "Panchkula", "Haryana", "134109", "+911722000000", "office@rlsb.in", null, "RLS Admin", "admin@rlsb.in", null, "Rlsb@2026"), J);
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        return (demo, (await res.Content.ReadFromJsonAsync<CreateSchoolResponse>(J))!.School.Id);
    }

    private static Task<int> CountAsync(AppDbContext db, string sql) =>
        db.Database.SqlQueryRaw<int>(sql).SingleAsync();

    [Fact]
    public async Task Every_school_table_has_forced_policies_and_the_app_role_cannot_bypass()
    {
        using var scope = api.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<ExecutionContextOverride>().RunAsSystem();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var unprotected = await db.Database.SqlQueryRaw<string>("""
            SELECT c.table_name AS "Value" FROM information_schema.columns c
            JOIN information_schema.tables t ON t.table_schema = c.table_schema AND t.table_name = c.table_name AND t.table_type = 'BASE TABLE'
            JOIN pg_class k ON k.relname = c.table_name AND k.relnamespace = 'public'::regnamespace
            WHERE c.table_schema = 'public' AND c.column_name = 'school_id'
              AND (NOT k.relrowsecurity OR NOT k.relforcerowsecurity
                   OR NOT EXISTS (SELECT 1 FROM pg_policies p WHERE p.tablename = c.table_name AND p.policyname = 'tenant_isolation'))
            """).ToListAsync();
        Assert.Empty(unprotected);
        Assert.True(await CountAsync(db, "SELECT count(*)::int AS \"Value\" FROM pg_policies WHERE policyname = 'tenant_isolation'") > 90);

        Assert.Equal("erp_app", await db.Database.SqlQueryRaw<string>("SELECT current_user::text AS \"Value\"").SingleAsync());
        Assert.Equal(0, await CountAsync(db, "SELECT count(*)::int AS \"Value\" FROM pg_roles WHERE rolname = 'erp_app' AND (rolbypassrls OR rolsuper)"));
    }

    [Fact]
    public async Task Inside_a_school_the_database_hides_other_schools_even_without_query_filters()
    {
        var (demo, other) = await SchoolsAsync();

        using (var s = api.Services.CreateScopeForSchool(demo))
        {
            var db = s.Get<AppDbContext>();
            var visible = await db.Users.IgnoreQueryFilters().Where(u => u.SchoolId != null).Select(u => u.SchoolId).Distinct().ToListAsync();
            Assert.Equal([demo], visible);
            Assert.Equal(0, await CountAsync(db, $"SELECT count(*)::int AS \"Value\" FROM users WHERE school_id = '{other}'"));
            Assert.Equal(0, await CountAsync(db, $"SELECT count(*)::int AS \"Value\" FROM roles WHERE school_id = '{other}'"));
            Assert.Equal(1, await CountAsync(db, "SELECT count(*)::int AS \"Value\" FROM schools"));
            Assert.True(await CountAsync(db, "SELECT count(*)::int AS \"Value\" FROM students") > 50);

            // Writes that target another school touch nothing.
            Assert.Equal(0, await db.Database.ExecuteSqlRawAsync($"UPDATE users SET full_name = 'x' WHERE school_id = '{other}'"));
            Assert.Equal(0, await db.Database.ExecuteSqlRawAsync($"DELETE FROM roles WHERE school_id = '{other}'"));
        }

        using (var s = api.Services.CreateScopeForSchool(other))
        {
            var db = s.Get<AppDbContext>();
            Assert.Equal(0, await CountAsync(db, "SELECT count(*)::int AS \"Value\" FROM students"));
            Assert.Equal(1, await CountAsync(db, "SELECT count(*)::int AS \"Value\" FROM users WHERE school_id IS NOT NULL"));
        }
    }

    [Fact]
    public async Task Moving_or_inserting_a_row_into_another_school_is_refused()
    {
        var (demo, other) = await SchoolsAsync();
        using var s = api.Services.CreateScopeForSchool(demo);
        var db = s.Get<AppDbContext>();
        var role = await db.Roles.Select(r => r.Id).FirstAsync();

        await using var tx = await db.Database.BeginTransactionAsync();
        var ex = await Assert.ThrowsAnyAsync<PostgresException>(() =>
            db.Database.ExecuteSqlRawAsync($"UPDATE roles SET school_id = '{other}' WHERE id = '{role}'"));
        Assert.Equal("42501", ex.SqlState);     // new row violates row-level security policy
        await tx.RollbackAsync();

        await using var tx2 = await db.Database.BeginTransactionAsync();
        var ex2 = await Assert.ThrowsAnyAsync<PostgresException>(() => db.Database.ExecuteSqlRawAsync(
            $"INSERT INTO school_settings (id, school_id, key, value, created_at) VALUES (gen_random_uuid(), '{other}', 'rls.test', '\"x\"', now())"));
        Assert.Equal("42501", ex2.SqlState);
        await tx2.RollbackAsync();
    }

    [Fact]
    public async Task System_context_sees_every_school_for_platform_work()
    {
        var (demo, other) = await SchoolsAsync();
        using var scope = api.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<ExecutionContextOverride>().RunAsSystem();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var ids = await db.Schools.Select(x => x.Id).ToListAsync();
        Assert.Contains(demo, ids);
        Assert.Contains(other, ids);
        Assert.Equal(2, await CountAsync(db, $"SELECT count(DISTINCT school_id)::int AS \"Value\" FROM users WHERE school_id IN ('{demo}', '{other}')"));
    }

    [Fact]
    public async Task Api_users_of_one_school_never_see_the_other()
    {
        var (_, other) = await SchoolsAsync();
        var b = await api.ClientForAsync("RLSB", "admin@rlsb.in", "Rlsb@2026");
        var students = await b.GetFromJsonAsync<System.Text.Json.JsonElement>("/api/v1/students?pageSize=5", J);
        Assert.Equal(0, students.GetProperty("totalCount").GetInt32());

        var demoAdmin = await api.ClientForAsync("DEMO", "admin@demo-school.in");
        // Even naming the other school in the super-admin header does nothing for a school user.
        demoAdmin.DefaultRequestHeaders.Add("X-School-Id", other.ToString());
        var mine = await demoAdmin.GetFromJsonAsync<System.Text.Json.JsonElement>("/api/v1/students?pageSize=5", J);
        Assert.True(mine.GetProperty("totalCount").GetInt32() > 50);
    }
}

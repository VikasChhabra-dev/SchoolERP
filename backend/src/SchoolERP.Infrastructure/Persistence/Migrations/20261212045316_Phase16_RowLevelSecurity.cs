using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SchoolERP.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Phase16_RowLevelSecurity : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Policies are (re)applied at startup by RowLevelSecuritySetup (role, grants, erp_apply_rls()).
            migrationBuilder.Sql(RowLevelSecurityFunction.Create);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$ DECLARE r record; BEGIN
                    FOR r IN SELECT tablename FROM pg_policies WHERE schemaname = 'public' AND policyname = 'tenant_isolation' LOOP
                        EXECUTE format('DROP POLICY tenant_isolation ON %I', r.tablename);
                        EXECUTE format('ALTER TABLE %I NO FORCE ROW LEVEL SECURITY', r.tablename);
                        EXECUTE format('ALTER TABLE %I DISABLE ROW LEVEL SECURITY', r.tablename);
                    END LOOP;
                END $$;
                """);
            migrationBuilder.Sql(RowLevelSecurityFunction.Drop);
        }
    }
}

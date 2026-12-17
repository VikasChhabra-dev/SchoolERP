using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SchoolERP.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Phase9_Fees : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_student_fee_assignments_student_id",
                table: "student_fee_assignments");

            migrationBuilder.DropIndex(
                name: "ix_fee_structures_academic_session_id",
                table: "fee_structures");

            migrationBuilder.DropIndex(
                name: "ix_fee_structure_items_fee_structure_id",
                table: "fee_structure_items");

            migrationBuilder.DropIndex(
                name: "ix_fee_installments_fee_structure_id",
                table: "fee_installments");

            migrationBuilder.DropIndex(
                name: "ix_fee_concessions_student_id",
                table: "fee_concessions");

            migrationBuilder.AlterColumn<string>(
                name: "reason",
                table: "late_fee_exemptions",
                type: "character varying(300)",
                maxLength: 300,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(500)",
                oldMaxLength: 500);

            migrationBuilder.AlterColumn<string>(
                name: "name",
                table: "fee_structures",
                type: "character varying(100)",
                maxLength: 100,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(500)",
                oldMaxLength: 500);

            migrationBuilder.AddColumn<bool>(
                name: "cancel_demands",
                table: "fee_refunds",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<Guid>(
                name: "completed_by",
                table: "fee_refunds",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "refund_mode",
                table: "fee_refunds",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "refund_payment_id",
                table: "fee_refunds",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "refund_reference",
                table: "fee_refunds",
                type: "character varying(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "rejection_reason",
                table: "fee_refunds",
                type: "character varying(300)",
                maxLength: 300,
                nullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "instrument_number",
                table: "fee_payments",
                type: "character varying(50)",
                maxLength: 50,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(500)",
                oldMaxLength: 500,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "idempotency_key",
                table: "fee_payments",
                type: "character varying(80)",
                maxLength: 80,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(500)",
                oldMaxLength: 500);

            migrationBuilder.AlterColumn<string>(
                name: "bank_name",
                table: "fee_payments",
                type: "character varying(80)",
                maxLength: 80,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(500)",
                oldMaxLength: 500,
                oldNullable: true);

            migrationBuilder.AddColumn<string>(
                name: "remarks",
                table: "fee_payments",
                type: "character varying(400)",
                maxLength: 400,
                nullable: true);

            migrationBuilder.AlterColumn<decimal>(
                name: "share_percent",
                table: "fee_installments",
                type: "numeric(7,4)",
                precision: 7,
                scale: 4,
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "numeric(18,2)",
                oldPrecision: 18,
                oldScale: 2);

            migrationBuilder.AlterColumn<string>(
                name: "name",
                table: "fee_installments",
                type: "character varying(60)",
                maxLength: 60,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(500)",
                oldMaxLength: 500);

            migrationBuilder.AddColumn<Guid>(
                name: "carried_forward_to_demand_id",
                table: "fee_demands",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "description",
                table: "fee_demands",
                type: "character varying(200)",
                maxLength: 200,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AlterColumn<string>(
                name: "reason",
                table: "fee_concessions",
                type: "character varying(300)",
                maxLength: 300,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(500)",
                oldMaxLength: 500);

            migrationBuilder.AlterColumn<string>(
                name: "reason",
                table: "fee_adjustments",
                type: "character varying(300)",
                maxLength: 300,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(500)",
                oldMaxLength: 500);

            migrationBuilder.AlterColumn<string>(
                name: "payment_reference",
                table: "employee_salaries",
                type: "character varying(320)",
                maxLength: 320,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(500)",
                oldMaxLength: 500,
                oldNullable: true);

            migrationBuilder.AddColumn<string>(
                name: "breakdown_json",
                table: "employee_salaries",
                type: "jsonb",
                maxLength: 500,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<int>(
                name: "days_in_month",
                table: "employee_salaries",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "designation",
                table: "employee_salaries",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "employee_code",
                table: "employee_salaries",
                type: "character varying(30)",
                maxLength: 30,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "employee_name",
                table: "employee_salaries",
                type: "character varying(150)",
                maxLength: 150,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "gross_earnings",
                table: "employee_salaries",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<bool>(
                name: "is_reversed",
                table: "employee_salaries",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<decimal>(
                name: "lop_amount",
                table: "employee_salaries",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "lop_days",
                table: "employee_salaries",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "payable_days",
                table: "employee_salaries",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<Guid>(
                name: "payroll_run_id",
                table: "employee_salaries",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "reversal_of_salary_id",
                table: "employee_salaries",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "employee_salary_structures",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    employee_id = table.Column<Guid>(type: "uuid", nullable: false),
                    employee_type = table.Column<int>(type: "integer", nullable: false),
                    effective_from = table.Column<DateOnly>(type: "date", nullable: false),
                    basic = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    components_json = table.Column<string>(type: "jsonb", maxLength: 500, nullable: false),
                    remarks = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    school_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_employee_salary_structures", x => x.id);
                    table.CheckConstraint("ck_salary_structures_basic_positive", "basic > 0");
                    table.ForeignKey(
                        name: "fk_employee_salary_structures_schools_school_id",
                        column: x => x.school_id,
                        principalTable: "schools",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "payroll_adjustments",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    employee_id = table.Column<Guid>(type: "uuid", nullable: false),
                    employee_type = table.Column<int>(type: "integer", nullable: false),
                    year = table.Column<int>(type: "integer", nullable: false),
                    month = table.Column<int>(type: "integer", nullable: false),
                    label = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    school_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_payroll_adjustments", x => x.id);
                    table.ForeignKey(
                        name: "fk_payroll_adjustments_schools_school_id",
                        column: x => x.school_id,
                        principalTable: "schools",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "payroll_runs",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    year = table.Column<int>(type: "integer", nullable: false),
                    month = table.Column<int>(type: "integer", nullable: false),
                    status = table.Column<int>(type: "integer", nullable: false),
                    finalized_by = table.Column<Guid>(type: "uuid", nullable: false),
                    finalized_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    notes = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    school_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_payroll_runs", x => x.id);
                    table.ForeignKey(
                        name: "fk_payroll_runs_schools_school_id",
                        column: x => x.school_id,
                        principalTable: "schools",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "student_fee_settlements",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    student_id = table.Column<Guid>(type: "uuid", nullable: false),
                    leaving_date = table.Column<DateOnly>(type: "date", nullable: false),
                    dues_outstanding = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    cancelled_amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    refund_requested = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    notes = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    settled_by = table.Column<Guid>(type: "uuid", nullable: false),
                    settled_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    school_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_student_fee_settlements", x => x.id);
                    table.ForeignKey(
                        name: "fk_student_fee_settlements_schools_school_id",
                        column: x => x.school_id,
                        principalTable: "schools",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_student_fee_assignments_student_id_academic_session_id",
                table: "student_fee_assignments",
                columns: new[] { "student_id", "academic_session_id" },
                unique: true,
                filter: "is_active");

            migrationBuilder.CreateIndex(
                name: "ix_student_fee_assignments_student_id_academic_session_id_fee_",
                table: "student_fee_assignments",
                columns: new[] { "student_id", "academic_session_id", "fee_structure_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_late_fee_exemptions_student_id_fee_demand_id",
                table: "late_fee_exemptions",
                columns: new[] { "student_id", "fee_demand_id" });

            migrationBuilder.CreateIndex(
                name: "ix_fee_structures_academic_session_id_class_id_section_id",
                table: "fee_structures",
                columns: new[] { "academic_session_id", "class_id", "section_id" });

            migrationBuilder.CreateIndex(
                name: "ix_fee_structure_items_fee_structure_id_fee_category_id",
                table: "fee_structure_items",
                columns: new[] { "fee_structure_id", "fee_category_id" },
                unique: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_fee_structure_items_amount_positive",
                table: "fee_structure_items",
                sql: "amount > 0");

            migrationBuilder.CreateIndex(
                name: "ix_fee_refunds_student_id_status",
                table: "fee_refunds",
                columns: new[] { "student_id", "status" });

            migrationBuilder.CreateIndex(
                name: "ix_fee_payments_cashier_collection_id",
                table: "fee_payments",
                column: "cashier_collection_id");

            migrationBuilder.CreateIndex(
                name: "ix_fee_installments_fee_structure_id_sequence",
                table: "fee_installments",
                columns: new[] { "fee_structure_id", "sequence" });

            migrationBuilder.CreateIndex(
                name: "ix_fee_concessions_student_id_academic_session_id",
                table: "fee_concessions",
                columns: new[] { "student_id", "academic_session_id" });

            migrationBuilder.CreateIndex(
                name: "ix_fee_adjustments_student_id",
                table: "fee_adjustments",
                column: "student_id");

            migrationBuilder.CreateIndex(
                name: "ix_employee_salaries_employee_id_employee_type_year_month",
                table: "employee_salaries",
                columns: new[] { "employee_id", "employee_type", "year", "month" });

            migrationBuilder.CreateIndex(
                name: "ix_employee_salaries_payroll_run_id",
                table: "employee_salaries",
                column: "payroll_run_id");

            migrationBuilder.CreateIndex(
                name: "ix_employee_salary_structures_school_id",
                table: "employee_salary_structures",
                column: "school_id");

            migrationBuilder.CreateIndex(
                name: "ix_employee_salary_structures_school_id_employee_id_employee_t",
                table: "employee_salary_structures",
                columns: new[] { "school_id", "employee_id", "employee_type", "effective_from" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_payroll_adjustments_school_id",
                table: "payroll_adjustments",
                column: "school_id");

            migrationBuilder.CreateIndex(
                name: "ix_payroll_adjustments_school_id_year_month",
                table: "payroll_adjustments",
                columns: new[] { "school_id", "year", "month" });

            migrationBuilder.CreateIndex(
                name: "ix_payroll_runs_school_id",
                table: "payroll_runs",
                column: "school_id");

            migrationBuilder.CreateIndex(
                name: "ix_payroll_runs_school_id_year_month",
                table: "payroll_runs",
                columns: new[] { "school_id", "year", "month" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_student_fee_settlements_school_id",
                table: "student_fee_settlements",
                column: "school_id");

            migrationBuilder.CreateIndex(
                name: "ix_student_fee_settlements_student_id",
                table: "student_fee_settlements",
                column: "student_id");

            // Students can now see their own fees (fees.read) by default, as in PermissionCatalog.DefaultGrants.
            migrationBuilder.Sql("""
                INSERT INTO role_permissions (id, role_id, permission_id, created_at)
                SELECT gen_random_uuid(), r.id, p.id, now()
                FROM roles r JOIN permissions p ON p.code = 'fees.read'
                WHERE r.system_role = 8 AND r.is_system
                  AND NOT EXISTS (SELECT 1 FROM role_permissions x WHERE x.role_id = r.id AND x.permission_id = p.id);
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "employee_salary_structures");

            migrationBuilder.DropTable(
                name: "payroll_adjustments");

            migrationBuilder.DropTable(
                name: "payroll_runs");

            migrationBuilder.DropTable(
                name: "student_fee_settlements");

            migrationBuilder.DropIndex(
                name: "ix_student_fee_assignments_student_id_academic_session_id",
                table: "student_fee_assignments");

            migrationBuilder.DropIndex(
                name: "ix_student_fee_assignments_student_id_academic_session_id_fee_",
                table: "student_fee_assignments");

            migrationBuilder.DropIndex(
                name: "ix_late_fee_exemptions_student_id_fee_demand_id",
                table: "late_fee_exemptions");

            migrationBuilder.DropIndex(
                name: "ix_fee_structures_academic_session_id_class_id_section_id",
                table: "fee_structures");

            migrationBuilder.DropIndex(
                name: "ix_fee_structure_items_fee_structure_id_fee_category_id",
                table: "fee_structure_items");

            migrationBuilder.DropCheckConstraint(
                name: "ck_fee_structure_items_amount_positive",
                table: "fee_structure_items");

            migrationBuilder.DropIndex(
                name: "ix_fee_refunds_student_id_status",
                table: "fee_refunds");

            migrationBuilder.DropIndex(
                name: "ix_fee_payments_cashier_collection_id",
                table: "fee_payments");

            migrationBuilder.DropIndex(
                name: "ix_fee_installments_fee_structure_id_sequence",
                table: "fee_installments");

            migrationBuilder.DropIndex(
                name: "ix_fee_concessions_student_id_academic_session_id",
                table: "fee_concessions");

            migrationBuilder.DropIndex(
                name: "ix_fee_adjustments_student_id",
                table: "fee_adjustments");

            migrationBuilder.DropIndex(
                name: "ix_employee_salaries_employee_id_employee_type_year_month",
                table: "employee_salaries");

            migrationBuilder.DropIndex(
                name: "ix_employee_salaries_payroll_run_id",
                table: "employee_salaries");

            migrationBuilder.DropColumn(
                name: "cancel_demands",
                table: "fee_refunds");

            migrationBuilder.DropColumn(
                name: "completed_by",
                table: "fee_refunds");

            migrationBuilder.DropColumn(
                name: "refund_mode",
                table: "fee_refunds");

            migrationBuilder.DropColumn(
                name: "refund_payment_id",
                table: "fee_refunds");

            migrationBuilder.DropColumn(
                name: "refund_reference",
                table: "fee_refunds");

            migrationBuilder.DropColumn(
                name: "rejection_reason",
                table: "fee_refunds");

            migrationBuilder.DropColumn(
                name: "remarks",
                table: "fee_payments");

            migrationBuilder.DropColumn(
                name: "carried_forward_to_demand_id",
                table: "fee_demands");

            migrationBuilder.DropColumn(
                name: "description",
                table: "fee_demands");

            migrationBuilder.DropColumn(
                name: "breakdown_json",
                table: "employee_salaries");

            migrationBuilder.DropColumn(
                name: "days_in_month",
                table: "employee_salaries");

            migrationBuilder.DropColumn(
                name: "designation",
                table: "employee_salaries");

            migrationBuilder.DropColumn(
                name: "employee_code",
                table: "employee_salaries");

            migrationBuilder.DropColumn(
                name: "employee_name",
                table: "employee_salaries");

            migrationBuilder.DropColumn(
                name: "gross_earnings",
                table: "employee_salaries");

            migrationBuilder.DropColumn(
                name: "is_reversed",
                table: "employee_salaries");

            migrationBuilder.DropColumn(
                name: "lop_amount",
                table: "employee_salaries");

            migrationBuilder.DropColumn(
                name: "lop_days",
                table: "employee_salaries");

            migrationBuilder.DropColumn(
                name: "payable_days",
                table: "employee_salaries");

            migrationBuilder.DropColumn(
                name: "payroll_run_id",
                table: "employee_salaries");

            migrationBuilder.DropColumn(
                name: "reversal_of_salary_id",
                table: "employee_salaries");

            migrationBuilder.AlterColumn<string>(
                name: "reason",
                table: "late_fee_exemptions",
                type: "character varying(500)",
                maxLength: 500,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(300)",
                oldMaxLength: 300);

            migrationBuilder.AlterColumn<string>(
                name: "name",
                table: "fee_structures",
                type: "character varying(500)",
                maxLength: 500,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(100)",
                oldMaxLength: 100);

            migrationBuilder.AlterColumn<string>(
                name: "instrument_number",
                table: "fee_payments",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(50)",
                oldMaxLength: 50,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "idempotency_key",
                table: "fee_payments",
                type: "character varying(500)",
                maxLength: 500,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(80)",
                oldMaxLength: 80);

            migrationBuilder.AlterColumn<string>(
                name: "bank_name",
                table: "fee_payments",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(80)",
                oldMaxLength: 80,
                oldNullable: true);

            migrationBuilder.AlterColumn<decimal>(
                name: "share_percent",
                table: "fee_installments",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "numeric(7,4)",
                oldPrecision: 7,
                oldScale: 4);

            migrationBuilder.AlterColumn<string>(
                name: "name",
                table: "fee_installments",
                type: "character varying(500)",
                maxLength: 500,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(60)",
                oldMaxLength: 60);

            migrationBuilder.AlterColumn<string>(
                name: "reason",
                table: "fee_concessions",
                type: "character varying(500)",
                maxLength: 500,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(300)",
                oldMaxLength: 300);

            migrationBuilder.AlterColumn<string>(
                name: "reason",
                table: "fee_adjustments",
                type: "character varying(500)",
                maxLength: 500,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(300)",
                oldMaxLength: 300);

            migrationBuilder.AlterColumn<string>(
                name: "payment_reference",
                table: "employee_salaries",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(320)",
                oldMaxLength: 320,
                oldNullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_student_fee_assignments_student_id",
                table: "student_fee_assignments",
                column: "student_id");

            migrationBuilder.CreateIndex(
                name: "ix_fee_structures_academic_session_id",
                table: "fee_structures",
                column: "academic_session_id");

            migrationBuilder.CreateIndex(
                name: "ix_fee_structure_items_fee_structure_id",
                table: "fee_structure_items",
                column: "fee_structure_id");

            migrationBuilder.CreateIndex(
                name: "ix_fee_installments_fee_structure_id",
                table: "fee_installments",
                column: "fee_structure_id");

            migrationBuilder.CreateIndex(
                name: "ix_fee_concessions_student_id",
                table: "fee_concessions",
                column: "student_id");
        }
    }
}

using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SchoolERP.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Phase6_Attendance : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_student_attendance_student_id_date",
                table: "student_attendance");

            migrationBuilder.DropIndex(
                name: "ix_leave_applications_student_id",
                table: "leave_applications");

            migrationBuilder.DropColumn(
                name: "leave_type",
                table: "employee_leaves");

            migrationBuilder.RenameColumn(
                name: "marked_by_teacher_id",
                table: "student_attendance",
                newName: "marked_by_user_id");

            migrationBuilder.RenameColumn(
                name: "approved_by",
                table: "employee_leaves",
                newName: "reviewed_by");

            migrationBuilder.AddColumn<int>(
                name: "period_number",
                table: "student_attendance",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<Guid>(
                name: "subject_id",
                table: "student_attendance",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "reviewed_at",
                table: "leave_applications",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "academic_session_id",
                table: "employee_leaves",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.AddColumn<Guid>(
                name: "applied_by_user_id",
                table: "employee_leaves",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.AddColumn<decimal>(
                name: "days",
                table: "employee_leaves",
                type: "numeric(5,1)",
                precision: 5,
                scale: 1,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<bool>(
                name: "is_half_day",
                table: "employee_leaves",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<Guid>(
                name: "leave_type_id",
                table: "employee_leaves",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.AddColumn<string>(
                name: "review_comment",
                table: "employee_leaves",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "reviewed_at",
                table: "employee_leaves",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "marked_by_user_id",
                table: "employee_attendance",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "attendance_registers",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    section_id = table.Column<Guid>(type: "uuid", nullable: false),
                    academic_session_id = table.Column<Guid>(type: "uuid", nullable: false),
                    date = table.Column<DateOnly>(type: "date", nullable: false),
                    period_number = table.Column<int>(type: "integer", nullable: false),
                    subject_id = table.Column<Guid>(type: "uuid", nullable: true),
                    marked_by_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    marked_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    reopened_until = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    reopened_by = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    school_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_attendance_registers", x => x.id);
                    table.ForeignKey(
                        name: "fk_attendance_registers_schools_school_id",
                        column: x => x.school_id,
                        principalTable: "schools",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_attendance_registers_sections_section_id",
                        column: x => x.section_id,
                        principalTable: "sections",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "leave_balance_adjustments",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    employee_id = table.Column<Guid>(type: "uuid", nullable: false),
                    employee_type = table.Column<int>(type: "integer", nullable: false),
                    leave_type_id = table.Column<Guid>(type: "uuid", nullable: false),
                    academic_session_id = table.Column<Guid>(type: "uuid", nullable: false),
                    days = table.Column<decimal>(type: "numeric(5,1)", precision: 5, scale: 1, nullable: false),
                    reason = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    school_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_leave_balance_adjustments", x => x.id);
                    table.ForeignKey(
                        name: "fk_leave_balance_adjustments_schools_school_id",
                        column: x => x.school_id,
                        principalTable: "schools",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "leave_types",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    name = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    annual_quota = table.Column<decimal>(type: "numeric(5,1)", precision: 5, scale: 1, nullable: true),
                    is_paid = table.Column<bool>(type: "boolean", nullable: false),
                    allow_half_day = table.Column<bool>(type: "boolean", nullable: false),
                    applies_to = table.Column<int>(type: "integer", nullable: true),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    school_id = table.Column<Guid>(type: "uuid", nullable: false),
                    is_deleted = table.Column<bool>(type: "boolean", nullable: false),
                    deleted_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    deleted_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_leave_types", x => x.id);
                    table.ForeignKey(
                        name: "fk_leave_types_schools_school_id",
                        column: x => x.school_id,
                        principalTable: "schools",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_student_attendance_academic_session_id_student_id_period_nu",
                table: "student_attendance",
                columns: new[] { "academic_session_id", "student_id", "period_number" });

            migrationBuilder.CreateIndex(
                name: "ix_student_attendance_student_id_date_period_number",
                table: "student_attendance",
                columns: new[] { "student_id", "date", "period_number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_leave_applications_student_id_from_date",
                table: "leave_applications",
                columns: new[] { "student_id", "from_date" });

            migrationBuilder.CreateIndex(
                name: "ix_employee_leaves_employee_id_employee_type_from_date",
                table: "employee_leaves",
                columns: new[] { "employee_id", "employee_type", "from_date" });

            migrationBuilder.CreateIndex(
                name: "ix_employee_leaves_leave_type_id",
                table: "employee_leaves",
                column: "leave_type_id");

            migrationBuilder.CreateIndex(
                name: "ix_employee_leaves_status_from_date",
                table: "employee_leaves",
                columns: new[] { "status", "from_date" });

            migrationBuilder.CreateIndex(
                name: "ix_attendance_registers_date",
                table: "attendance_registers",
                column: "date");

            migrationBuilder.CreateIndex(
                name: "ix_attendance_registers_school_id",
                table: "attendance_registers",
                column: "school_id");

            migrationBuilder.CreateIndex(
                name: "ix_attendance_registers_section_id_date_period_number",
                table: "attendance_registers",
                columns: new[] { "section_id", "date", "period_number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_leave_balance_adjustments_employee_id_employee_type_academi",
                table: "leave_balance_adjustments",
                columns: new[] { "employee_id", "employee_type", "academic_session_id" });

            migrationBuilder.CreateIndex(
                name: "ix_leave_balance_adjustments_school_id",
                table: "leave_balance_adjustments",
                column: "school_id");

            migrationBuilder.CreateIndex(
                name: "ix_leave_types_school_id",
                table: "leave_types",
                column: "school_id");

            migrationBuilder.CreateIndex(
                name: "ix_leave_types_school_id_code",
                table: "leave_types",
                columns: new[] { "school_id", "code" },
                unique: true,
                filter: "is_deleted = false");

            migrationBuilder.AddForeignKey(
                name: "fk_employee_leaves_leave_types_leave_type_id",
                table: "employee_leaves",
                column: "leave_type_id",
                principalTable: "leave_types",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
            // Schools created before Phase 6 get the same default leave types as new schools (editable afterwards).
            // employee_leaves had no writer before this phase, so no existing rows need a leave type.
            migrationBuilder.Sql(@"
INSERT INTO leave_types (id, school_id, code, name, annual_quota, is_paid, allow_half_day, applies_to, is_active, is_deleted, created_at)
SELECT gen_random_uuid(), s.id, v.code, v.name, v.quota, v.paid, v.half, NULL, true, false, now()
FROM schools s
CROSS JOIN (VALUES ('CL', 'Casual Leave', 12.0::numeric, true, true), ('SL', 'Sick Leave', 10.0, true, true),
                   ('EL', 'Earned Leave', 15.0, true, false), ('LWP', 'Leave Without Pay', NULL, false, true)) AS v(code, name, quota, paid, half)
WHERE NOT EXISTS (SELECT 1 FROM leave_types t WHERE t.school_id = s.id);");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_employee_leaves_leave_types_leave_type_id",
                table: "employee_leaves");

            migrationBuilder.DropTable(
                name: "attendance_registers");

            migrationBuilder.DropTable(
                name: "leave_balance_adjustments");

            migrationBuilder.DropTable(
                name: "leave_types");

            migrationBuilder.DropIndex(
                name: "ix_student_attendance_academic_session_id_student_id_period_nu",
                table: "student_attendance");

            migrationBuilder.DropIndex(
                name: "ix_student_attendance_student_id_date_period_number",
                table: "student_attendance");

            migrationBuilder.DropIndex(
                name: "ix_leave_applications_student_id_from_date",
                table: "leave_applications");

            migrationBuilder.DropIndex(
                name: "ix_employee_leaves_employee_id_employee_type_from_date",
                table: "employee_leaves");

            migrationBuilder.DropIndex(
                name: "ix_employee_leaves_leave_type_id",
                table: "employee_leaves");

            migrationBuilder.DropIndex(
                name: "ix_employee_leaves_status_from_date",
                table: "employee_leaves");

            migrationBuilder.DropColumn(
                name: "period_number",
                table: "student_attendance");

            migrationBuilder.DropColumn(
                name: "subject_id",
                table: "student_attendance");

            migrationBuilder.DropColumn(
                name: "reviewed_at",
                table: "leave_applications");

            migrationBuilder.DropColumn(
                name: "academic_session_id",
                table: "employee_leaves");

            migrationBuilder.DropColumn(
                name: "applied_by_user_id",
                table: "employee_leaves");

            migrationBuilder.DropColumn(
                name: "days",
                table: "employee_leaves");

            migrationBuilder.DropColumn(
                name: "is_half_day",
                table: "employee_leaves");

            migrationBuilder.DropColumn(
                name: "leave_type_id",
                table: "employee_leaves");

            migrationBuilder.DropColumn(
                name: "review_comment",
                table: "employee_leaves");

            migrationBuilder.DropColumn(
                name: "reviewed_at",
                table: "employee_leaves");

            migrationBuilder.DropColumn(
                name: "marked_by_user_id",
                table: "employee_attendance");

            migrationBuilder.RenameColumn(
                name: "marked_by_user_id",
                table: "student_attendance",
                newName: "marked_by_teacher_id");

            migrationBuilder.RenameColumn(
                name: "reviewed_by",
                table: "employee_leaves",
                newName: "approved_by");

            migrationBuilder.AddColumn<string>(
                name: "leave_type",
                table: "employee_leaves",
                type: "character varying(500)",
                maxLength: 500,
                nullable: false,
                defaultValue: "");

            migrationBuilder.CreateIndex(
                name: "ix_student_attendance_student_id_date",
                table: "student_attendance",
                columns: new[] { "student_id", "date" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_leave_applications_student_id",
                table: "leave_applications",
                column: "student_id");
        }
    }
}

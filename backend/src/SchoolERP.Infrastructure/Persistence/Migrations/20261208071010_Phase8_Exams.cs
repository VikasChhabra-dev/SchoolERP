using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SchoolERP.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Phase8_Exams : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_report_cards_examination_id",
                table: "report_cards");

            migrationBuilder.DropIndex(
                name: "ix_examination_subjects_examination_id",
                table: "examination_subjects");

            migrationBuilder.RenameColumn(
                name: "entered_by_teacher_id",
                table: "student_marks",
                newName: "entered_by_user_id");

            migrationBuilder.AlterColumn<decimal>(
                name: "theory_marks",
                table: "student_marks",
                type: "numeric(6,2)",
                precision: 6,
                scale: 2,
                nullable: true,
                oldClrType: typeof(decimal),
                oldType: "numeric(18,2)",
                oldPrecision: 18,
                oldScale: 2,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "remarks",
                table: "student_marks",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(500)",
                oldMaxLength: 500,
                oldNullable: true);

            migrationBuilder.AlterColumn<decimal>(
                name: "practical_marks",
                table: "student_marks",
                type: "numeric(6,2)",
                precision: 6,
                scale: 2,
                nullable: true,
                oldClrType: typeof(decimal),
                oldType: "numeric(18,2)",
                oldPrecision: 18,
                oldScale: 2,
                oldNullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "is_exempt",
                table: "student_marks",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AlterColumn<decimal>(
                name: "total_obtained",
                table: "report_cards",
                type: "numeric(8,2)",
                precision: 8,
                scale: 2,
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "numeric(18,2)",
                oldPrecision: 18,
                oldScale: 2);

            migrationBuilder.AlterColumn<decimal>(
                name: "total_max",
                table: "report_cards",
                type: "numeric(8,2)",
                precision: 8,
                scale: 2,
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "numeric(18,2)",
                oldPrecision: 18,
                oldScale: 2);

            migrationBuilder.AlterColumn<decimal>(
                name: "percentage",
                table: "report_cards",
                type: "numeric(5,2)",
                precision: 5,
                scale: 2,
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "numeric(18,2)",
                oldPrecision: 18,
                oldScale: 2);

            migrationBuilder.AddColumn<int>(
                name: "failed_subjects",
                table: "report_cards",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<bool>(
                name: "passed",
                table: "report_cards",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "present_days",
                table: "report_cards",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "section_id",
                table: "report_cards",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "section_rank",
                table: "report_cards",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "working_days",
                table: "report_cards",
                type: "integer",
                nullable: true);

            migrationBuilder.AlterColumn<decimal>(
                name: "weightage_percent",
                table: "examinations",
                type: "numeric(5,2)",
                precision: 5,
                scale: 2,
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "numeric(18,2)",
                oldPrecision: 18,
                oldScale: 2);

            migrationBuilder.AlterColumn<string>(
                name: "name",
                table: "examinations",
                type: "character varying(120)",
                maxLength: 120,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(500)",
                oldMaxLength: 500);

            migrationBuilder.AlterColumn<string>(
                name: "exam_type",
                table: "examinations",
                type: "character varying(40)",
                maxLength: 40,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(500)",
                oldMaxLength: 500);

            migrationBuilder.AddColumn<string>(
                name: "principal_remarks",
                table: "examinations",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "published_by",
                table: "examinations",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "show_rank",
                table: "examinations",
                type: "boolean",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AlterColumn<decimal>(
                name: "passing_marks",
                table: "examination_subjects",
                type: "numeric(6,2)",
                precision: 6,
                scale: 2,
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "numeric(18,2)",
                oldPrecision: 18,
                oldScale: 2);

            migrationBuilder.AlterColumn<decimal>(
                name: "max_theory_marks",
                table: "examination_subjects",
                type: "numeric(6,2)",
                precision: 6,
                scale: 2,
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "numeric(18,2)",
                oldPrecision: 18,
                oldScale: 2);

            migrationBuilder.AlterColumn<decimal>(
                name: "max_practical_marks",
                table: "examination_subjects",
                type: "numeric(6,2)",
                precision: 6,
                scale: 2,
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "numeric(18,2)",
                oldPrecision: 18,
                oldScale: 2);

            migrationBuilder.CreateTable(
                name: "marks_sheets",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    examination_subject_id = table.Column<Guid>(type: "uuid", nullable: false),
                    section_id = table.Column<Guid>(type: "uuid", nullable: false),
                    status = table.Column<int>(type: "integer", nullable: false),
                    submitted_by = table.Column<Guid>(type: "uuid", nullable: true),
                    submitted_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    approved_by = table.Column<Guid>(type: "uuid", nullable: true),
                    approved_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    return_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    school_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_marks_sheets", x => x.id);
                    table.ForeignKey(
                        name: "fk_marks_sheets_examination_subjects_examination_subject_id",
                        column: x => x.examination_subject_id,
                        principalTable: "examination_subjects",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_marks_sheets_schools_school_id",
                        column: x => x.school_id,
                        principalTable: "schools",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_marks_sheets_sections_section_id",
                        column: x => x.section_id,
                        principalTable: "sections",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_report_cards_examination_id_section_id",
                table: "report_cards",
                columns: new[] { "examination_id", "section_id" });

            migrationBuilder.CreateIndex(
                name: "ix_examinations_academic_session_id_start_date",
                table: "examinations",
                columns: new[] { "academic_session_id", "start_date" });

            migrationBuilder.CreateIndex(
                name: "ix_examination_subjects_examination_id_class_id_subject_id",
                table: "examination_subjects",
                columns: new[] { "examination_id", "class_id", "subject_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_marks_sheets_examination_subject_id_section_id",
                table: "marks_sheets",
                columns: new[] { "examination_subject_id", "section_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_marks_sheets_school_id",
                table: "marks_sheets",
                column: "school_id");

            migrationBuilder.CreateIndex(
                name: "ix_marks_sheets_section_id",
                table: "marks_sheets",
                column: "section_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "marks_sheets");

            migrationBuilder.DropIndex(
                name: "ix_report_cards_examination_id_section_id",
                table: "report_cards");

            migrationBuilder.DropIndex(
                name: "ix_examinations_academic_session_id_start_date",
                table: "examinations");

            migrationBuilder.DropIndex(
                name: "ix_examination_subjects_examination_id_class_id_subject_id",
                table: "examination_subjects");

            migrationBuilder.DropColumn(
                name: "is_exempt",
                table: "student_marks");

            migrationBuilder.DropColumn(
                name: "failed_subjects",
                table: "report_cards");

            migrationBuilder.DropColumn(
                name: "passed",
                table: "report_cards");

            migrationBuilder.DropColumn(
                name: "present_days",
                table: "report_cards");

            migrationBuilder.DropColumn(
                name: "section_id",
                table: "report_cards");

            migrationBuilder.DropColumn(
                name: "section_rank",
                table: "report_cards");

            migrationBuilder.DropColumn(
                name: "working_days",
                table: "report_cards");

            migrationBuilder.DropColumn(
                name: "principal_remarks",
                table: "examinations");

            migrationBuilder.DropColumn(
                name: "published_by",
                table: "examinations");

            migrationBuilder.DropColumn(
                name: "show_rank",
                table: "examinations");

            migrationBuilder.RenameColumn(
                name: "entered_by_user_id",
                table: "student_marks",
                newName: "entered_by_teacher_id");

            migrationBuilder.AlterColumn<decimal>(
                name: "theory_marks",
                table: "student_marks",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: true,
                oldClrType: typeof(decimal),
                oldType: "numeric(6,2)",
                oldPrecision: 6,
                oldScale: 2,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "remarks",
                table: "student_marks",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(200)",
                oldMaxLength: 200,
                oldNullable: true);

            migrationBuilder.AlterColumn<decimal>(
                name: "practical_marks",
                table: "student_marks",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: true,
                oldClrType: typeof(decimal),
                oldType: "numeric(6,2)",
                oldPrecision: 6,
                oldScale: 2,
                oldNullable: true);

            migrationBuilder.AlterColumn<decimal>(
                name: "total_obtained",
                table: "report_cards",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "numeric(8,2)",
                oldPrecision: 8,
                oldScale: 2);

            migrationBuilder.AlterColumn<decimal>(
                name: "total_max",
                table: "report_cards",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "numeric(8,2)",
                oldPrecision: 8,
                oldScale: 2);

            migrationBuilder.AlterColumn<decimal>(
                name: "percentage",
                table: "report_cards",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "numeric(5,2)",
                oldPrecision: 5,
                oldScale: 2);

            migrationBuilder.AlterColumn<decimal>(
                name: "weightage_percent",
                table: "examinations",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "numeric(5,2)",
                oldPrecision: 5,
                oldScale: 2);

            migrationBuilder.AlterColumn<string>(
                name: "name",
                table: "examinations",
                type: "character varying(500)",
                maxLength: 500,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(120)",
                oldMaxLength: 120);

            migrationBuilder.AlterColumn<string>(
                name: "exam_type",
                table: "examinations",
                type: "character varying(500)",
                maxLength: 500,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(40)",
                oldMaxLength: 40);

            migrationBuilder.AlterColumn<decimal>(
                name: "passing_marks",
                table: "examination_subjects",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "numeric(6,2)",
                oldPrecision: 6,
                oldScale: 2);

            migrationBuilder.AlterColumn<decimal>(
                name: "max_theory_marks",
                table: "examination_subjects",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "numeric(6,2)",
                oldPrecision: 6,
                oldScale: 2);

            migrationBuilder.AlterColumn<decimal>(
                name: "max_practical_marks",
                table: "examination_subjects",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "numeric(6,2)",
                oldPrecision: 6,
                oldScale: 2);

            migrationBuilder.CreateIndex(
                name: "ix_report_cards_examination_id",
                table: "report_cards",
                column: "examination_id");

            migrationBuilder.CreateIndex(
                name: "ix_examination_subjects_examination_id",
                table: "examination_subjects",
                column: "examination_id");
        }
    }
}

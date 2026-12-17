using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SchoolERP.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Phase11_Timetable : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_timetables_section_id",
                table: "timetables");

            migrationBuilder.DropIndex(
                name: "ix_timetable_periods_teacher_id_day_start_time",
                table: "timetable_periods");

            migrationBuilder.DropIndex(
                name: "ix_substitute_assignments_timetable_period_id",
                table: "substitute_assignments");

            migrationBuilder.AddColumn<bool>(
                name: "is_published",
                table: "timetables",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "notes",
                table: "timetables",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "published_at",
                table: "timetables",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "published_by_user_id",
                table: "timetables",
                type: "uuid",
                nullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "room",
                table: "timetable_periods",
                type: "character varying(40)",
                maxLength: 40,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(500)",
                oldMaxLength: 500,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "reason",
                table: "substitute_assignments",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(500)",
                oldMaxLength: 500,
                oldNullable: true);

            migrationBuilder.AddColumn<int>(
                name: "period_number",
                table: "substitute_assignments",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<Guid>(
                name: "section_id",
                table: "substitute_assignments",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.AddColumn<Guid>(
                name: "subject_id",
                table: "substitute_assignments",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_timetables_one_draft_per_section",
                table: "timetables",
                column: "section_id",
                unique: true,
                filter: "is_published = false");

            migrationBuilder.CreateIndex(
                name: "ix_timetables_section_id_is_published_effective_from",
                table: "timetables",
                columns: new[] { "section_id", "is_published", "effective_from" });

            migrationBuilder.CreateIndex(
                name: "ix_timetable_periods_teacher_id_day_period_number",
                table: "timetable_periods",
                columns: new[] { "teacher_id", "day", "period_number" });

            migrationBuilder.CreateIndex(
                name: "ix_substitute_assignments_school_id_date_period_number_substit",
                table: "substitute_assignments",
                columns: new[] { "school_id", "date", "period_number", "substitute_teacher_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_substitute_assignments_school_id_section_id_date",
                table: "substitute_assignments",
                columns: new[] { "school_id", "section_id", "date" });

            migrationBuilder.CreateIndex(
                name: "ix_substitute_assignments_timetable_period_id_date",
                table: "substitute_assignments",
                columns: new[] { "timetable_period_id", "date" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_timetables_one_draft_per_section",
                table: "timetables");

            migrationBuilder.DropIndex(
                name: "ix_timetables_section_id_is_published_effective_from",
                table: "timetables");

            migrationBuilder.DropIndex(
                name: "ix_timetable_periods_teacher_id_day_period_number",
                table: "timetable_periods");

            migrationBuilder.DropIndex(
                name: "ix_substitute_assignments_school_id_date_period_number_substit",
                table: "substitute_assignments");

            migrationBuilder.DropIndex(
                name: "ix_substitute_assignments_school_id_section_id_date",
                table: "substitute_assignments");

            migrationBuilder.DropIndex(
                name: "ix_substitute_assignments_timetable_period_id_date",
                table: "substitute_assignments");

            migrationBuilder.DropColumn(
                name: "is_published",
                table: "timetables");

            migrationBuilder.DropColumn(
                name: "notes",
                table: "timetables");

            migrationBuilder.DropColumn(
                name: "published_at",
                table: "timetables");

            migrationBuilder.DropColumn(
                name: "published_by_user_id",
                table: "timetables");

            migrationBuilder.DropColumn(
                name: "period_number",
                table: "substitute_assignments");

            migrationBuilder.DropColumn(
                name: "section_id",
                table: "substitute_assignments");

            migrationBuilder.DropColumn(
                name: "subject_id",
                table: "substitute_assignments");

            migrationBuilder.AlterColumn<string>(
                name: "room",
                table: "timetable_periods",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(40)",
                oldMaxLength: 40,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "reason",
                table: "substitute_assignments",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(200)",
                oldMaxLength: 200,
                oldNullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_timetables_section_id",
                table: "timetables",
                column: "section_id");

            migrationBuilder.CreateIndex(
                name: "ix_timetable_periods_teacher_id_day_start_time",
                table: "timetable_periods",
                columns: new[] { "teacher_id", "day", "start_time" });

            migrationBuilder.CreateIndex(
                name: "ix_substitute_assignments_timetable_period_id",
                table: "substitute_assignments",
                column: "timetable_period_id");
        }
    }
}

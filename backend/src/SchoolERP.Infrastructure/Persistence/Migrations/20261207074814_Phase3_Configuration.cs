using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SchoolERP.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Phase3_Configuration : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_class_subjects_class_id",
                table: "class_subjects");

            migrationBuilder.CreateIndex(
                name: "ix_holidays_academic_session_id_from_date",
                table: "holidays",
                columns: new[] { "academic_session_id", "from_date" });

            migrationBuilder.CreateIndex(
                name: "ix_events_school_id_starts_at",
                table: "events",
                columns: new[] { "school_id", "starts_at" });

            migrationBuilder.CreateIndex(
                name: "ix_class_subjects_class_id_subject_id_academic_session_id",
                table: "class_subjects",
                columns: new[] { "class_id", "subject_id", "academic_session_id" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_holidays_academic_session_id_from_date",
                table: "holidays");

            migrationBuilder.DropIndex(
                name: "ix_events_school_id_starts_at",
                table: "events");

            migrationBuilder.DropIndex(
                name: "ix_class_subjects_class_id_subject_id_academic_session_id",
                table: "class_subjects");

            migrationBuilder.CreateIndex(
                name: "ix_class_subjects_class_id",
                table: "class_subjects",
                column: "class_id");
        }
    }
}

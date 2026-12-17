using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SchoolERP.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Phase16_SecurityIndexes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "ix_otp_codes_code_hash",
                table: "otp_codes",
                column: "code_hash");

            migrationBuilder.CreateIndex(
                name: "ix_otp_codes_user_id_purpose_created_at",
                table: "otp_codes",
                columns: new[] { "user_id", "purpose", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ix_login_histories_created_at",
                table: "login_histories",
                column: "created_at");

            migrationBuilder.CreateIndex(
                name: "ix_login_histories_user_id_created_at",
                table: "login_histories",
                columns: new[] { "user_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ix_audit_logs_school_id_created_at",
                table: "audit_logs",
                columns: new[] { "school_id", "created_at" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_otp_codes_code_hash",
                table: "otp_codes");

            migrationBuilder.DropIndex(
                name: "ix_otp_codes_user_id_purpose_created_at",
                table: "otp_codes");

            migrationBuilder.DropIndex(
                name: "ix_login_histories_created_at",
                table: "login_histories");

            migrationBuilder.DropIndex(
                name: "ix_login_histories_user_id_created_at",
                table: "login_histories");

            migrationBuilder.DropIndex(
                name: "ix_audit_logs_school_id_created_at",
                table: "audit_logs");
        }
    }
}

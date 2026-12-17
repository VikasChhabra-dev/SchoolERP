using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SchoolERP.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Phase14_OnlineAdmission : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<string>(
                name: "status",
                table: "admission_enquiries",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(500)",
                oldMaxLength: 500);

            migrationBuilder.AlterColumn<string>(
                name: "source",
                table: "admission_enquiries",
                type: "character varying(30)",
                maxLength: 30,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(500)",
                oldMaxLength: 500,
                oldNullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "application_id",
                table: "admission_enquiries",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "class_id",
                table: "admission_enquiries",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "closed_reason",
                table: "admission_enquiries",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "last_contacted_at",
                table: "admission_enquiries",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "next_follow_up_on",
                table: "admission_enquiries",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "notes",
                table: "admission_enquiries",
                type: "character varying(8000)",
                maxLength: 8000,
                nullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "document_type",
                table: "admission_documents",
                type: "character varying(40)",
                maxLength: 40,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(500)",
                oldMaxLength: 500);

            migrationBuilder.AddColumn<bool>(
                name: "is_rejected",
                table: "admission_documents",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "is_verified",
                table: "admission_documents",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "review_note",
                table: "admission_documents",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "reviewed_by",
                table: "admission_documents",
                type: "uuid",
                nullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "tracking_token",
                table: "admission_applications",
                type: "character varying(100)",
                maxLength: 100,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(500)",
                oldMaxLength: 500);

            migrationBuilder.AddColumn<string>(
                name: "applicant_email",
                table: "admission_applications",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "applicant_mobile",
                table: "admission_applications",
                type: "character varying(15)",
                maxLength: 15,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<DateOnly>(
                name: "date_of_birth",
                table: "admission_applications",
                type: "date",
                nullable: false,
                defaultValue: new DateOnly(1, 1, 1));

            migrationBuilder.AddColumn<DateTime>(
                name: "decided_at",
                table: "admission_applications",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "enrolled_at",
                table: "admission_applications",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "fee_due",
                table: "admission_applications",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<bool>(
                name: "fee_waived",
                table: "admission_applications",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "gender",
                table: "admission_applications",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTime>(
                name: "interview_at",
                table: "admission_applications",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "interview_note",
                table: "admission_applications",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "sibling_student_id",
                table: "admission_applications",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "source",
                table: "admission_applications",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "student_name",
                table: "admission_applications",
                type: "character varying(150)",
                maxLength: 150,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<DateTime>(
                name: "submitted_at",
                table: "admission_applications",
                type: "timestamp with time zone",
                nullable: false,
                defaultValue: new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified));

            migrationBuilder.AddColumn<int>(
                name: "tracking_failures",
                table: "admission_applications",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<uint>(
                name: "xmin",
                table: "admission_applications",
                type: "xid",
                rowVersion: true,
                nullable: false,
                defaultValue: 0u);

            migrationBuilder.CreateTable(
                name: "admission_activities",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    admission_application_id = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    text = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    visible = table.Column<bool>(type: "boolean", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    school_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_admission_activities", x => x.id);
                    table.ForeignKey(
                        name: "fk_admission_activities_admission_applications_admission_appli",
                        column: x => x.admission_application_id,
                        principalTable: "admission_applications",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_admission_activities_schools_school_id",
                        column: x => x.school_id,
                        principalTable: "schools",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "admission_fee_payments",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    admission_application_id = table.Column<Guid>(type: "uuid", nullable: false),
                    method = table.Column<int>(type: "integer", nullable: false),
                    gateway = table.Column<int>(type: "integer", nullable: false),
                    amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    status = table.Column<int>(type: "integer", nullable: false),
                    merchant_order_ref = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    gateway_order_id = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    gateway_session_id = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    gateway_payment_id = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    is_test_mode = table.Column<bool>(type: "boolean", nullable: false),
                    checkout_token_hash = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    checkout_token_expires_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    paid_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    failure_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    receipt_number = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    counter_mode = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    reference = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    recorded_by = table.Column<Guid>(type: "uuid", nullable: true),
                    settled_via = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    school_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_admission_fee_payments", x => x.id);
                    table.ForeignKey(
                        name: "fk_admission_fee_payments_admission_applications_admission_app",
                        column: x => x.admission_application_id,
                        principalTable: "admission_applications",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_admission_fee_payments_schools_school_id",
                        column: x => x.school_id,
                        principalTable: "schools",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_admission_enquiries_school_id_status_next_follow_up_on",
                table: "admission_enquiries",
                columns: new[] { "school_id", "status", "next_follow_up_on" });

            migrationBuilder.CreateIndex(
                name: "ix_admission_applications_academic_session_id",
                table: "admission_applications",
                column: "academic_session_id");

            migrationBuilder.CreateIndex(
                name: "ix_admission_applications_class_id",
                table: "admission_applications",
                column: "class_id");

            migrationBuilder.CreateIndex(
                name: "ix_admission_applications_school_id_academic_session_id_class_",
                table: "admission_applications",
                columns: new[] { "school_id", "academic_session_id", "class_id", "status" });

            migrationBuilder.CreateIndex(
                name: "ix_admission_applications_school_id_applicant_mobile",
                table: "admission_applications",
                columns: new[] { "school_id", "applicant_mobile" });

            migrationBuilder.CreateIndex(
                name: "ix_admission_activities_admission_application_id_at",
                table: "admission_activities",
                columns: new[] { "admission_application_id", "at" });

            migrationBuilder.CreateIndex(
                name: "ix_admission_activities_school_id",
                table: "admission_activities",
                column: "school_id");

            migrationBuilder.CreateIndex(
                name: "ix_admission_fee_payments_admission_application_id",
                table: "admission_fee_payments",
                column: "admission_application_id");

            migrationBuilder.CreateIndex(
                name: "ix_admission_fee_payments_checkout_token_hash",
                table: "admission_fee_payments",
                column: "checkout_token_hash",
                unique: true,
                filter: "checkout_token_hash IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_admission_fee_payments_gateway_gateway_order_id",
                table: "admission_fee_payments",
                columns: new[] { "gateway", "gateway_order_id" });

            migrationBuilder.CreateIndex(
                name: "ix_admission_fee_payments_school_id",
                table: "admission_fee_payments",
                column: "school_id");

            migrationBuilder.CreateIndex(
                name: "ix_admission_fee_payments_school_id_merchant_order_ref",
                table: "admission_fee_payments",
                columns: new[] { "school_id", "merchant_order_ref" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "fk_admission_applications_academic_sessions_academic_session_id",
                table: "admission_applications",
                column: "academic_session_id",
                principalTable: "academic_sessions",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_admission_applications_classes_class_id",
                table: "admission_applications",
                column: "class_id",
                principalTable: "classes",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_admission_applications_academic_sessions_academic_session_id",
                table: "admission_applications");

            migrationBuilder.DropForeignKey(
                name: "fk_admission_applications_classes_class_id",
                table: "admission_applications");

            migrationBuilder.DropTable(
                name: "admission_activities");

            migrationBuilder.DropTable(
                name: "admission_fee_payments");

            migrationBuilder.DropIndex(
                name: "ix_admission_enquiries_school_id_status_next_follow_up_on",
                table: "admission_enquiries");

            migrationBuilder.DropIndex(
                name: "ix_admission_applications_academic_session_id",
                table: "admission_applications");

            migrationBuilder.DropIndex(
                name: "ix_admission_applications_class_id",
                table: "admission_applications");

            migrationBuilder.DropIndex(
                name: "ix_admission_applications_school_id_academic_session_id_class_",
                table: "admission_applications");

            migrationBuilder.DropIndex(
                name: "ix_admission_applications_school_id_applicant_mobile",
                table: "admission_applications");

            migrationBuilder.DropColumn(
                name: "application_id",
                table: "admission_enquiries");

            migrationBuilder.DropColumn(
                name: "class_id",
                table: "admission_enquiries");

            migrationBuilder.DropColumn(
                name: "closed_reason",
                table: "admission_enquiries");

            migrationBuilder.DropColumn(
                name: "last_contacted_at",
                table: "admission_enquiries");

            migrationBuilder.DropColumn(
                name: "next_follow_up_on",
                table: "admission_enquiries");

            migrationBuilder.DropColumn(
                name: "notes",
                table: "admission_enquiries");

            migrationBuilder.DropColumn(
                name: "is_rejected",
                table: "admission_documents");

            migrationBuilder.DropColumn(
                name: "is_verified",
                table: "admission_documents");

            migrationBuilder.DropColumn(
                name: "review_note",
                table: "admission_documents");

            migrationBuilder.DropColumn(
                name: "reviewed_by",
                table: "admission_documents");

            migrationBuilder.DropColumn(
                name: "applicant_email",
                table: "admission_applications");

            migrationBuilder.DropColumn(
                name: "applicant_mobile",
                table: "admission_applications");

            migrationBuilder.DropColumn(
                name: "date_of_birth",
                table: "admission_applications");

            migrationBuilder.DropColumn(
                name: "decided_at",
                table: "admission_applications");

            migrationBuilder.DropColumn(
                name: "enrolled_at",
                table: "admission_applications");

            migrationBuilder.DropColumn(
                name: "fee_due",
                table: "admission_applications");

            migrationBuilder.DropColumn(
                name: "fee_waived",
                table: "admission_applications");

            migrationBuilder.DropColumn(
                name: "gender",
                table: "admission_applications");

            migrationBuilder.DropColumn(
                name: "interview_at",
                table: "admission_applications");

            migrationBuilder.DropColumn(
                name: "interview_note",
                table: "admission_applications");

            migrationBuilder.DropColumn(
                name: "sibling_student_id",
                table: "admission_applications");

            migrationBuilder.DropColumn(
                name: "source",
                table: "admission_applications");

            migrationBuilder.DropColumn(
                name: "student_name",
                table: "admission_applications");

            migrationBuilder.DropColumn(
                name: "submitted_at",
                table: "admission_applications");

            migrationBuilder.DropColumn(
                name: "tracking_failures",
                table: "admission_applications");

            migrationBuilder.DropColumn(
                name: "xmin",
                table: "admission_applications");

            migrationBuilder.AlterColumn<string>(
                name: "status",
                table: "admission_enquiries",
                type: "character varying(500)",
                maxLength: 500,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(20)",
                oldMaxLength: 20);

            migrationBuilder.AlterColumn<string>(
                name: "source",
                table: "admission_enquiries",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(30)",
                oldMaxLength: 30,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "document_type",
                table: "admission_documents",
                type: "character varying(500)",
                maxLength: 500,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(40)",
                oldMaxLength: 40);

            migrationBuilder.AlterColumn<string>(
                name: "tracking_token",
                table: "admission_applications",
                type: "character varying(500)",
                maxLength: 500,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(100)",
                oldMaxLength: 100);
        }
    }
}

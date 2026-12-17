using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SchoolERP.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Phase10_OnlinePayments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_payment_gateway_events_gateway_event_id",
                table: "payment_gateway_events");

            migrationBuilder.DropIndex(
                name: "ix_bank_reconciliations_gateway_gateway_payment_id",
                table: "bank_reconciliations");

            migrationBuilder.AlterColumn<string>(
                name: "gateway_payment_id",
                table: "payment_transactions",
                type: "character varying(80)",
                maxLength: 80,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(500)",
                oldMaxLength: 500,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "gateway_order_id",
                table: "payment_transactions",
                type: "character varying(80)",
                maxLength: 80,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(500)",
                oldMaxLength: 500);

            migrationBuilder.AlterColumn<string>(
                name: "failure_reason",
                table: "payment_transactions",
                type: "character varying(300)",
                maxLength: 300,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(500)",
                oldMaxLength: 500,
                oldNullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "captured_amount",
                table: "payment_transactions",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "checkout_token_expires_at",
                table: "payment_transactions",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "checkout_token_hash",
                table: "payment_transactions",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "fee_payment_id",
                table: "payment_transactions",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "gateway_session_id",
                table: "payment_transactions",
                type: "character varying(400)",
                maxLength: 400,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "is_test_mode",
                table: "payment_transactions",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTime>(
                name: "last_checked_at",
                table: "payment_transactions",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "merchant_order_ref",
                table: "payment_transactions",
                type: "character varying(45)",
                maxLength: 45,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<bool>(
                name: "needs_review",
                table: "payment_transactions",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<Guid>(
                name: "receipt_id",
                table: "payment_transactions",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "review_note",
                table: "payment_transactions",
                type: "character varying(300)",
                maxLength: 300,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "reviewed_at",
                table: "payment_transactions",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "reviewed_by",
                table: "payment_transactions",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "settled_via",
                table: "payment_transactions",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "payload_json",
                table: "payment_gateway_events",
                type: "text",
                maxLength: 500,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "jsonb",
                oldMaxLength: 500);

            migrationBuilder.AlterColumn<string>(
                name: "event_type",
                table: "payment_gateway_events",
                type: "character varying(80)",
                maxLength: 80,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(500)",
                oldMaxLength: 500);

            migrationBuilder.AlterColumn<string>(
                name: "event_id",
                table: "payment_gateway_events",
                type: "character varying(120)",
                maxLength: 120,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(500)",
                oldMaxLength: 500);

            migrationBuilder.AlterColumn<string>(
                name: "key_id",
                table: "payment_gateway_configs",
                type: "character varying(100)",
                maxLength: 100,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(500)",
                oldMaxLength: 500);

            migrationBuilder.AddColumn<string>(
                name: "last_test_result",
                table: "payment_gateway_configs",
                type: "character varying(300)",
                maxLength: 300,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "last_tested_at",
                table: "payment_gateway_configs",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "secret_hint",
                table: "payment_gateway_configs",
                type: "character varying(8)",
                maxLength: 8,
                nullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "settlement_id",
                table: "bank_reconciliations",
                type: "character varying(80)",
                maxLength: 80,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(500)",
                oldMaxLength: 500,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "notes",
                table: "bank_reconciliations",
                type: "character varying(300)",
                maxLength: 300,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(500)",
                oldMaxLength: 500,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "gateway_payment_id",
                table: "bank_reconciliations",
                type: "character varying(80)",
                maxLength: 80,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(500)",
                oldMaxLength: 500);

            migrationBuilder.AddColumn<string>(
                name: "entry_type",
                table: "bank_reconciliations",
                type: "character varying(10)",
                maxLength: 10,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<decimal>(
                name: "gateway_tax",
                table: "bank_reconciliations",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<Guid>(
                name: "import_id",
                table: "bank_reconciliations",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "resolved_at",
                table: "bank_reconciliations",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "resolved_by",
                table: "bank_reconciliations",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "reconciliation_imports",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    gateway = table.Column<int>(type: "integer", nullable: false),
                    file_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    rows = table.Column<int>(type: "integer", nullable: false),
                    matched = table.Column<int>(type: "integer", nullable: false),
                    mismatched = table.Column<int>(type: "integer", nullable: false),
                    unmatched = table.Column<int>(type: "integer", nullable: false),
                    skipped = table.Column<int>(type: "integer", nullable: false),
                    imported_by = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    school_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_reconciliation_imports", x => x.id);
                    table.ForeignKey(
                        name: "fk_reconciliation_imports_schools_school_id",
                        column: x => x.school_id,
                        principalTable: "schools",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_payment_transactions_checkout_token_hash",
                table: "payment_transactions",
                column: "checkout_token_hash",
                unique: true,
                filter: "checkout_token_hash IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_payment_transactions_school_id_merchant_order_ref",
                table: "payment_transactions",
                columns: new[] { "school_id", "merchant_order_ref" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_payment_transactions_school_id_status_created_at",
                table: "payment_transactions",
                columns: new[] { "school_id", "status", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ix_payment_transactions_student_id",
                table: "payment_transactions",
                column: "student_id");

            migrationBuilder.CreateIndex(
                name: "ix_payment_gateway_events_school_id_gateway_event_id",
                table: "payment_gateway_events",
                columns: new[] { "school_id", "gateway", "event_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_bank_reconciliations_school_id_gateway_gateway_payment_id_e",
                table: "bank_reconciliations",
                columns: new[] { "school_id", "gateway", "gateway_payment_id", "entry_type" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_bank_reconciliations_school_id_status",
                table: "bank_reconciliations",
                columns: new[] { "school_id", "status" });

            migrationBuilder.CreateIndex(
                name: "ix_reconciliation_imports_school_id",
                table: "reconciliation_imports",
                column: "school_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "reconciliation_imports");

            migrationBuilder.DropIndex(
                name: "ix_payment_transactions_checkout_token_hash",
                table: "payment_transactions");

            migrationBuilder.DropIndex(
                name: "ix_payment_transactions_school_id_merchant_order_ref",
                table: "payment_transactions");

            migrationBuilder.DropIndex(
                name: "ix_payment_transactions_school_id_status_created_at",
                table: "payment_transactions");

            migrationBuilder.DropIndex(
                name: "ix_payment_transactions_student_id",
                table: "payment_transactions");

            migrationBuilder.DropIndex(
                name: "ix_payment_gateway_events_school_id_gateway_event_id",
                table: "payment_gateway_events");

            migrationBuilder.DropIndex(
                name: "ix_bank_reconciliations_school_id_gateway_gateway_payment_id_e",
                table: "bank_reconciliations");

            migrationBuilder.DropIndex(
                name: "ix_bank_reconciliations_school_id_status",
                table: "bank_reconciliations");

            migrationBuilder.DropColumn(
                name: "captured_amount",
                table: "payment_transactions");

            migrationBuilder.DropColumn(
                name: "checkout_token_expires_at",
                table: "payment_transactions");

            migrationBuilder.DropColumn(
                name: "checkout_token_hash",
                table: "payment_transactions");

            migrationBuilder.DropColumn(
                name: "fee_payment_id",
                table: "payment_transactions");

            migrationBuilder.DropColumn(
                name: "gateway_session_id",
                table: "payment_transactions");

            migrationBuilder.DropColumn(
                name: "is_test_mode",
                table: "payment_transactions");

            migrationBuilder.DropColumn(
                name: "last_checked_at",
                table: "payment_transactions");

            migrationBuilder.DropColumn(
                name: "merchant_order_ref",
                table: "payment_transactions");

            migrationBuilder.DropColumn(
                name: "needs_review",
                table: "payment_transactions");

            migrationBuilder.DropColumn(
                name: "receipt_id",
                table: "payment_transactions");

            migrationBuilder.DropColumn(
                name: "review_note",
                table: "payment_transactions");

            migrationBuilder.DropColumn(
                name: "reviewed_at",
                table: "payment_transactions");

            migrationBuilder.DropColumn(
                name: "reviewed_by",
                table: "payment_transactions");

            migrationBuilder.DropColumn(
                name: "settled_via",
                table: "payment_transactions");

            migrationBuilder.DropColumn(
                name: "last_test_result",
                table: "payment_gateway_configs");

            migrationBuilder.DropColumn(
                name: "last_tested_at",
                table: "payment_gateway_configs");

            migrationBuilder.DropColumn(
                name: "secret_hint",
                table: "payment_gateway_configs");

            migrationBuilder.DropColumn(
                name: "entry_type",
                table: "bank_reconciliations");

            migrationBuilder.DropColumn(
                name: "gateway_tax",
                table: "bank_reconciliations");

            migrationBuilder.DropColumn(
                name: "import_id",
                table: "bank_reconciliations");

            migrationBuilder.DropColumn(
                name: "resolved_at",
                table: "bank_reconciliations");

            migrationBuilder.DropColumn(
                name: "resolved_by",
                table: "bank_reconciliations");

            migrationBuilder.AlterColumn<string>(
                name: "gateway_payment_id",
                table: "payment_transactions",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(80)",
                oldMaxLength: 80,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "gateway_order_id",
                table: "payment_transactions",
                type: "character varying(500)",
                maxLength: 500,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(80)",
                oldMaxLength: 80);

            migrationBuilder.AlterColumn<string>(
                name: "failure_reason",
                table: "payment_transactions",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(300)",
                oldMaxLength: 300,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "payload_json",
                table: "payment_gateway_events",
                type: "jsonb",
                maxLength: 500,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "text",
                oldMaxLength: 500);

            migrationBuilder.AlterColumn<string>(
                name: "event_type",
                table: "payment_gateway_events",
                type: "character varying(500)",
                maxLength: 500,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(80)",
                oldMaxLength: 80);

            migrationBuilder.AlterColumn<string>(
                name: "event_id",
                table: "payment_gateway_events",
                type: "character varying(500)",
                maxLength: 500,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(120)",
                oldMaxLength: 120);

            migrationBuilder.AlterColumn<string>(
                name: "key_id",
                table: "payment_gateway_configs",
                type: "character varying(500)",
                maxLength: 500,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(100)",
                oldMaxLength: 100);

            migrationBuilder.AlterColumn<string>(
                name: "settlement_id",
                table: "bank_reconciliations",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(80)",
                oldMaxLength: 80,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "notes",
                table: "bank_reconciliations",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(300)",
                oldMaxLength: 300,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "gateway_payment_id",
                table: "bank_reconciliations",
                type: "character varying(500)",
                maxLength: 500,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(80)",
                oldMaxLength: 80);

            migrationBuilder.CreateIndex(
                name: "ix_payment_gateway_events_gateway_event_id",
                table: "payment_gateway_events",
                columns: new[] { "gateway", "event_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_bank_reconciliations_gateway_gateway_payment_id",
                table: "bank_reconciliations",
                columns: new[] { "gateway", "gateway_payment_id" },
                unique: true);
        }
    }
}

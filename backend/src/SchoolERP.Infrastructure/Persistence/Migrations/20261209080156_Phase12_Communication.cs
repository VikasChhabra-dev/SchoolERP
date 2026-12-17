using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SchoolERP.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Phase12_Communication : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<string>(
                name: "status",
                table: "parent_teacher_meetings",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(500)",
                oldMaxLength: 500);

            migrationBuilder.AlterColumn<string>(
                name: "notes",
                table: "parent_teacher_meetings",
                type: "character varying(2000)",
                maxLength: 2000,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(500)",
                oldMaxLength: 500,
                oldNullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "awaiting_user_id",
                table: "parent_teacher_meetings",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "mode",
                table: "parent_teacher_meetings",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<Guid>(
                name: "requested_by_user_id",
                table: "parent_teacher_meetings",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.AddColumn<string>(
                name: "response",
                table: "parent_teacher_meetings",
                type: "character varying(300)",
                maxLength: 300,
                nullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "provider_message_id",
                table: "notification_logs",
                type: "character varying(1000)",
                maxLength: 1000,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(500)",
                oldMaxLength: 500,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "destination",
                table: "notification_logs",
                type: "character varying(200)",
                maxLength: 200,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(500)",
                oldMaxLength: 500);

            migrationBuilder.AddColumn<DateTime>(
                name: "delivered_at",
                table: "notification_logs",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "next_attempt_at",
                table: "notification_logs",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "receipt_check_at",
                table: "notification_logs",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "sent_at",
                table: "notification_logs",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "attachment_file_id",
                table: "messages",
                type: "uuid",
                nullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "title",
                table: "announcements",
                type: "character varying(200)",
                maxLength: 200,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(500)",
                oldMaxLength: 500);

            migrationBuilder.AddColumn<string>(
                name: "audience_groups",
                table: "announcements",
                type: "character varying(60)",
                maxLength: 60,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "extra_channels",
                table: "announcements",
                type: "character varying(60)",
                maxLength: 60,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "is_urgent",
                table: "announcements",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTime>(
                name: "published_at",
                table: "announcements",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "recipient_count",
                table: "announcements",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<bool>(
                name: "requires_acknowledgement",
                table: "announcements",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "status",
                table: "announcements",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "withdraw_reason",
                table: "announcements",
                type: "character varying(300)",
                maxLength: 300,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "withdrawn_at",
                table: "announcements",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "announcement_recipients",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    announcement_id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    role = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    student_id = table.Column<Guid>(type: "uuid", nullable: true),
                    section_id = table.Column<Guid>(type: "uuid", nullable: true),
                    read_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    acknowledged_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    reminded_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    school_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_announcement_recipients", x => x.id);
                    table.ForeignKey(
                        name: "fk_announcement_recipients_announcements_announcement_id",
                        column: x => x.announcement_id,
                        principalTable: "announcements",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_announcement_recipients_schools_school_id",
                        column: x => x.school_id,
                        principalTable: "schools",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "message_threads",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    subject = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    category = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    student_id = table.Column<Guid>(type: "uuid", nullable: true),
                    parent_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    staff_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    started_by_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    is_resolved = table.Column<bool>(type: "boolean", nullable: false),
                    resolved_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    resolved_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    last_message_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    last_message_preview = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    parent_unread = table.Column<int>(type: "integer", nullable: false),
                    staff_unread = table.Column<int>(type: "integer", nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    school_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_message_threads", x => x.id);
                    table.ForeignKey(
                        name: "fk_message_threads_schools_school_id",
                        column: x => x.school_id,
                        principalTable: "schools",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "messaging_channel_configs",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    channel = table.Column<int>(type: "integer", nullable: false),
                    provider = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    is_enabled = table.Column<bool>(type: "boolean", nullable: false),
                    sender_id = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    username = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    encrypted_secret = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    secret_hint = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: true),
                    settings_json = table.Column<string>(type: "jsonb", maxLength: 500, nullable: false),
                    last_tested_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    last_test_result = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    school_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_messaging_channel_configs", x => x.id);
                    table.ForeignKey(
                        name: "fk_messaging_channel_configs_schools_school_id",
                        column: x => x.school_id,
                        principalTable: "schools",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_parent_teacher_meetings_parent_id_scheduled_at",
                table: "parent_teacher_meetings",
                columns: new[] { "parent_id", "scheduled_at" });

            migrationBuilder.CreateIndex(
                name: "ix_parent_teacher_meetings_teacher_id_scheduled_at",
                table: "parent_teacher_meetings",
                columns: new[] { "teacher_id", "scheduled_at" });

            migrationBuilder.CreateIndex(
                name: "ix_notifications_user_id_created_at",
                table: "notifications",
                columns: new[] { "user_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ix_notification_logs_school_id_channel_created_at",
                table: "notification_logs",
                columns: new[] { "school_id", "channel", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ix_notification_logs_status_next_attempt_at",
                table: "notification_logs",
                columns: new[] { "status", "next_attempt_at" });

            migrationBuilder.CreateIndex(
                name: "ix_notification_logs_status_receipt_check_at",
                table: "notification_logs",
                columns: new[] { "status", "receipt_check_at" });

            migrationBuilder.CreateIndex(
                name: "ix_announcements_school_id_status_publish_at",
                table: "announcements",
                columns: new[] { "school_id", "status", "publish_at" });

            migrationBuilder.CreateIndex(
                name: "ix_announcement_recipients_announcement_id_user_id",
                table: "announcement_recipients",
                columns: new[] { "announcement_id", "user_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_announcement_recipients_school_id",
                table: "announcement_recipients",
                column: "school_id");

            migrationBuilder.CreateIndex(
                name: "ix_announcement_recipients_user_id_read_at",
                table: "announcement_recipients",
                columns: new[] { "user_id", "read_at" });

            migrationBuilder.CreateIndex(
                name: "ix_message_threads_parent_user_id_last_message_at",
                table: "message_threads",
                columns: new[] { "parent_user_id", "last_message_at" });

            migrationBuilder.CreateIndex(
                name: "ix_message_threads_school_id",
                table: "message_threads",
                column: "school_id");

            migrationBuilder.CreateIndex(
                name: "ix_message_threads_staff_user_id_last_message_at",
                table: "message_threads",
                columns: new[] { "staff_user_id", "last_message_at" });

            migrationBuilder.CreateIndex(
                name: "ix_messaging_channel_configs_school_id",
                table: "messaging_channel_configs",
                column: "school_id");

            migrationBuilder.CreateIndex(
                name: "ix_messaging_channel_configs_school_id_channel",
                table: "messaging_channel_configs",
                columns: new[] { "school_id", "channel" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "fk_messages_message_threads_thread_id",
                table: "messages",
                column: "thread_id",
                principalTable: "message_threads",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_messages_message_threads_thread_id",
                table: "messages");

            migrationBuilder.DropTable(
                name: "announcement_recipients");

            migrationBuilder.DropTable(
                name: "message_threads");

            migrationBuilder.DropTable(
                name: "messaging_channel_configs");

            migrationBuilder.DropIndex(
                name: "ix_parent_teacher_meetings_parent_id_scheduled_at",
                table: "parent_teacher_meetings");

            migrationBuilder.DropIndex(
                name: "ix_parent_teacher_meetings_teacher_id_scheduled_at",
                table: "parent_teacher_meetings");

            migrationBuilder.DropIndex(
                name: "ix_notifications_user_id_created_at",
                table: "notifications");

            migrationBuilder.DropIndex(
                name: "ix_notification_logs_school_id_channel_created_at",
                table: "notification_logs");

            migrationBuilder.DropIndex(
                name: "ix_notification_logs_status_next_attempt_at",
                table: "notification_logs");

            migrationBuilder.DropIndex(
                name: "ix_notification_logs_status_receipt_check_at",
                table: "notification_logs");

            migrationBuilder.DropIndex(
                name: "ix_announcements_school_id_status_publish_at",
                table: "announcements");

            migrationBuilder.DropColumn(
                name: "awaiting_user_id",
                table: "parent_teacher_meetings");

            migrationBuilder.DropColumn(
                name: "mode",
                table: "parent_teacher_meetings");

            migrationBuilder.DropColumn(
                name: "requested_by_user_id",
                table: "parent_teacher_meetings");

            migrationBuilder.DropColumn(
                name: "response",
                table: "parent_teacher_meetings");

            migrationBuilder.DropColumn(
                name: "delivered_at",
                table: "notification_logs");

            migrationBuilder.DropColumn(
                name: "next_attempt_at",
                table: "notification_logs");

            migrationBuilder.DropColumn(
                name: "receipt_check_at",
                table: "notification_logs");

            migrationBuilder.DropColumn(
                name: "sent_at",
                table: "notification_logs");

            migrationBuilder.DropColumn(
                name: "attachment_file_id",
                table: "messages");

            migrationBuilder.DropColumn(
                name: "audience_groups",
                table: "announcements");

            migrationBuilder.DropColumn(
                name: "extra_channels",
                table: "announcements");

            migrationBuilder.DropColumn(
                name: "is_urgent",
                table: "announcements");

            migrationBuilder.DropColumn(
                name: "published_at",
                table: "announcements");

            migrationBuilder.DropColumn(
                name: "recipient_count",
                table: "announcements");

            migrationBuilder.DropColumn(
                name: "requires_acknowledgement",
                table: "announcements");

            migrationBuilder.DropColumn(
                name: "status",
                table: "announcements");

            migrationBuilder.DropColumn(
                name: "withdraw_reason",
                table: "announcements");

            migrationBuilder.DropColumn(
                name: "withdrawn_at",
                table: "announcements");

            migrationBuilder.AlterColumn<string>(
                name: "status",
                table: "parent_teacher_meetings",
                type: "character varying(500)",
                maxLength: 500,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(20)",
                oldMaxLength: 20);

            migrationBuilder.AlterColumn<string>(
                name: "notes",
                table: "parent_teacher_meetings",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(2000)",
                oldMaxLength: 2000,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "provider_message_id",
                table: "notification_logs",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(1000)",
                oldMaxLength: 1000,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "destination",
                table: "notification_logs",
                type: "character varying(500)",
                maxLength: 500,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(200)",
                oldMaxLength: 200);

            migrationBuilder.AlterColumn<string>(
                name: "title",
                table: "announcements",
                type: "character varying(500)",
                maxLength: 500,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(200)",
                oldMaxLength: 200);
        }
    }
}

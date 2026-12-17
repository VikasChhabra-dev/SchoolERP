using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SchoolERP.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Phase13_LibraryTransport : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_transport_stops_transport_route_id",
                table: "transport_stops");

            migrationBuilder.DropIndex(
                name: "ix_student_transport_mappings_transport_stop_id",
                table: "student_transport_mappings");

            migrationBuilder.DropIndex(
                name: "ix_book_returns_book_issue_id",
                table: "book_returns");

            migrationBuilder.AlterColumn<string>(
                name: "registration_number",
                table: "vehicles",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(500)",
                oldMaxLength: 500);

            migrationBuilder.AlterColumn<string>(
                name: "gps_device_id",
                table: "vehicles",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(500)",
                oldMaxLength: 500,
                oldNullable: true);

            migrationBuilder.AddColumn<string>(
                name: "gps_key_hash",
                table: "vehicles",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "last_latitude",
                table: "vehicles",
                type: "numeric(10,7)",
                precision: 10,
                scale: 7,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "last_longitude",
                table: "vehicles",
                type: "numeric(10,7)",
                precision: 10,
                scale: 7,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "last_seen_at",
                table: "vehicles",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "last_speed_kmph",
                table: "vehicles",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "permit_valid_till",
                table: "vehicles",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "puc_valid_till",
                table: "vehicles",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "vehicle_type",
                table: "vehicles",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AlterColumn<string>(
                name: "name",
                table: "transport_stops",
                type: "character varying(120)",
                maxLength: 120,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(500)",
                oldMaxLength: 500);

            migrationBuilder.AlterColumn<decimal>(
                name: "longitude",
                table: "transport_stops",
                type: "numeric(10,7)",
                precision: 10,
                scale: 7,
                nullable: true,
                oldClrType: typeof(decimal),
                oldType: "numeric(18,2)",
                oldPrecision: 18,
                oldScale: 2,
                oldNullable: true);

            migrationBuilder.AlterColumn<decimal>(
                name: "latitude",
                table: "transport_stops",
                type: "numeric(10,7)",
                precision: 10,
                scale: 7,
                nullable: true,
                oldClrType: typeof(decimal),
                oldType: "numeric(18,2)",
                oldPrecision: 18,
                oldScale: 2,
                oldNullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "is_active",
                table: "transport_stops",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "landmark",
                table: "transport_stops",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "code",
                table: "transport_routes",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "is_active",
                table: "transport_routes",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "notes",
                table: "student_transport_mappings",
                type: "character varying(300)",
                maxLength: 300,
                nullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "title",
                table: "library_books",
                type: "character varying(300)",
                maxLength: 300,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(500)",
                oldMaxLength: 500);

            migrationBuilder.AlterColumn<string>(
                name: "isbn",
                table: "library_books",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(500)",
                oldMaxLength: 500,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "category",
                table: "library_books",
                type: "character varying(80)",
                maxLength: 80,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(500)",
                oldMaxLength: 500,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "author",
                table: "library_books",
                type: "character varying(200)",
                maxLength: 200,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(500)",
                oldMaxLength: 500);

            migrationBuilder.AddColumn<string>(
                name: "language",
                table: "library_books",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "price",
                table: "library_books",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "published_year",
                table: "library_books",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "reference_only",
                table: "library_books",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "is_active",
                table: "drivers",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "police_verified",
                table: "drivers",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AlterColumn<string>(
                name: "condition",
                table: "book_returns",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(500)",
                oldMaxLength: 500,
                oldNullable: true);

            migrationBuilder.AddColumn<int>(
                name: "days_late",
                table: "book_returns",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<Guid>(
                name: "fee_demand_id",
                table: "book_returns",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "fine_note",
                table: "book_returns",
                type: "character varying(300)",
                maxLength: 300,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "fine_waived",
                table: "book_returns",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "lost",
                table: "book_returns",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AlterColumn<Guid>(
                name: "borrower_user_id",
                table: "book_issues",
                type: "uuid",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uuid");

            migrationBuilder.AddColumn<Guid>(
                name: "employee_id",
                table: "book_issues",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "employee_type",
                table: "book_issues",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "library_book_copy_id",
                table: "book_issues",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.AddColumn<int>(
                name: "renewals",
                table: "book_issues",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.CreateTable(
                name: "library_book_copies",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    library_book_id = table.Column<Guid>(type: "uuid", nullable: false),
                    accession_number = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    status = table.Column<int>(type: "integer", nullable: false),
                    acquired_on = table.Column<DateOnly>(type: "date", nullable: true),
                    notes = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    school_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_library_book_copies", x => x.id);
                    table.ForeignKey(
                        name: "fk_library_book_copies_library_books_library_book_id",
                        column: x => x.library_book_id,
                        principalTable: "library_books",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_library_book_copies_schools_school_id",
                        column: x => x.school_id,
                        principalTable: "schools",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "library_reservations",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    library_book_id = table.Column<Guid>(type: "uuid", nullable: false),
                    student_id = table.Column<Guid>(type: "uuid", nullable: true),
                    employee_id = table.Column<Guid>(type: "uuid", nullable: true),
                    employee_type = table.Column<int>(type: "integer", nullable: true),
                    borrower_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    status = table.Column<int>(type: "integer", nullable: false),
                    held_copy_id = table.Column<Guid>(type: "uuid", nullable: true),
                    ready_until = table.Column<DateOnly>(type: "date", nullable: true),
                    closed_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    school_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_library_reservations", x => x.id);
                    table.ForeignKey(
                        name: "fk_library_reservations_library_books_library_book_id",
                        column: x => x.library_book_id,
                        principalTable: "library_books",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_library_reservations_schools_school_id",
                        column: x => x.school_id,
                        principalTable: "schools",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "vehicle_locations",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    vehicle_id = table.Column<Guid>(type: "uuid", nullable: false),
                    recorded_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    latitude = table.Column<decimal>(type: "numeric(10,7)", precision: 10, scale: 7, nullable: false),
                    longitude = table.Column<decimal>(type: "numeric(10,7)", precision: 10, scale: 7, nullable: false),
                    speed_kmph = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    heading = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    school_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_vehicle_locations", x => x.id);
                    table.ForeignKey(
                        name: "fk_vehicle_locations_schools_school_id",
                        column: x => x.school_id,
                        principalTable: "schools",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_vehicles_gps_device_id",
                table: "vehicles",
                column: "gps_device_id",
                unique: true,
                filter: "gps_device_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_transport_stops_transport_route_id_sequence",
                table: "transport_stops",
                columns: new[] { "transport_route_id", "sequence" });

            migrationBuilder.CreateIndex(
                name: "ix_student_transport_mappings_transport_stop_id_to_date",
                table: "student_transport_mappings",
                columns: new[] { "transport_stop_id", "to_date" });

            migrationBuilder.CreateIndex(
                name: "ix_library_books_school_id_title",
                table: "library_books",
                columns: new[] { "school_id", "title" });

            migrationBuilder.CreateIndex(
                name: "ix_book_returns_book_issue_id",
                table: "book_returns",
                column: "book_issue_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_book_issues_employee_id_status",
                table: "book_issues",
                columns: new[] { "employee_id", "status" });

            migrationBuilder.CreateIndex(
                name: "ix_book_issues_library_book_copy_id",
                table: "book_issues",
                column: "library_book_copy_id",
                unique: true,
                filter: "status IN (1, 4)");

            migrationBuilder.CreateIndex(
                name: "ix_book_issues_school_id_status_due_on",
                table: "book_issues",
                columns: new[] { "school_id", "status", "due_on" });

            migrationBuilder.CreateIndex(
                name: "ix_book_issues_student_id_status",
                table: "book_issues",
                columns: new[] { "student_id", "status" });

            migrationBuilder.CreateIndex(
                name: "ix_library_book_copies_library_book_id",
                table: "library_book_copies",
                column: "library_book_id");

            migrationBuilder.CreateIndex(
                name: "ix_library_book_copies_school_id",
                table: "library_book_copies",
                column: "school_id");

            migrationBuilder.CreateIndex(
                name: "ix_library_book_copies_school_id_accession_number",
                table: "library_book_copies",
                columns: new[] { "school_id", "accession_number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_library_reservations_library_book_id_status_created_at",
                table: "library_reservations",
                columns: new[] { "library_book_id", "status", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ix_library_reservations_school_id",
                table: "library_reservations",
                column: "school_id");

            migrationBuilder.CreateIndex(
                name: "ix_vehicle_locations_school_id",
                table: "vehicle_locations",
                column: "school_id");

            migrationBuilder.CreateIndex(
                name: "ix_vehicle_locations_vehicle_id_recorded_at",
                table: "vehicle_locations",
                columns: new[] { "vehicle_id", "recorded_at" });

            migrationBuilder.AddForeignKey(
                name: "fk_book_issues_library_book_copies_library_book_copy_id",
                table: "book_issues",
                column: "library_book_copy_id",
                principalTable: "library_book_copies",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_book_issues_library_book_copies_library_book_copy_id",
                table: "book_issues");

            migrationBuilder.DropTable(
                name: "library_book_copies");

            migrationBuilder.DropTable(
                name: "library_reservations");

            migrationBuilder.DropTable(
                name: "vehicle_locations");

            migrationBuilder.DropIndex(
                name: "ix_vehicles_gps_device_id",
                table: "vehicles");

            migrationBuilder.DropIndex(
                name: "ix_transport_stops_transport_route_id_sequence",
                table: "transport_stops");

            migrationBuilder.DropIndex(
                name: "ix_student_transport_mappings_transport_stop_id_to_date",
                table: "student_transport_mappings");

            migrationBuilder.DropIndex(
                name: "ix_library_books_school_id_title",
                table: "library_books");

            migrationBuilder.DropIndex(
                name: "ix_book_returns_book_issue_id",
                table: "book_returns");

            migrationBuilder.DropIndex(
                name: "ix_book_issues_employee_id_status",
                table: "book_issues");

            migrationBuilder.DropIndex(
                name: "ix_book_issues_library_book_copy_id",
                table: "book_issues");

            migrationBuilder.DropIndex(
                name: "ix_book_issues_school_id_status_due_on",
                table: "book_issues");

            migrationBuilder.DropIndex(
                name: "ix_book_issues_student_id_status",
                table: "book_issues");

            migrationBuilder.DropColumn(
                name: "gps_key_hash",
                table: "vehicles");

            migrationBuilder.DropColumn(
                name: "last_latitude",
                table: "vehicles");

            migrationBuilder.DropColumn(
                name: "last_longitude",
                table: "vehicles");

            migrationBuilder.DropColumn(
                name: "last_seen_at",
                table: "vehicles");

            migrationBuilder.DropColumn(
                name: "last_speed_kmph",
                table: "vehicles");

            migrationBuilder.DropColumn(
                name: "permit_valid_till",
                table: "vehicles");

            migrationBuilder.DropColumn(
                name: "puc_valid_till",
                table: "vehicles");

            migrationBuilder.DropColumn(
                name: "vehicle_type",
                table: "vehicles");

            migrationBuilder.DropColumn(
                name: "is_active",
                table: "transport_stops");

            migrationBuilder.DropColumn(
                name: "landmark",
                table: "transport_stops");

            migrationBuilder.DropColumn(
                name: "code",
                table: "transport_routes");

            migrationBuilder.DropColumn(
                name: "is_active",
                table: "transport_routes");

            migrationBuilder.DropColumn(
                name: "notes",
                table: "student_transport_mappings");

            migrationBuilder.DropColumn(
                name: "language",
                table: "library_books");

            migrationBuilder.DropColumn(
                name: "price",
                table: "library_books");

            migrationBuilder.DropColumn(
                name: "published_year",
                table: "library_books");

            migrationBuilder.DropColumn(
                name: "reference_only",
                table: "library_books");

            migrationBuilder.DropColumn(
                name: "is_active",
                table: "drivers");

            migrationBuilder.DropColumn(
                name: "police_verified",
                table: "drivers");

            migrationBuilder.DropColumn(
                name: "days_late",
                table: "book_returns");

            migrationBuilder.DropColumn(
                name: "fee_demand_id",
                table: "book_returns");

            migrationBuilder.DropColumn(
                name: "fine_note",
                table: "book_returns");

            migrationBuilder.DropColumn(
                name: "fine_waived",
                table: "book_returns");

            migrationBuilder.DropColumn(
                name: "lost",
                table: "book_returns");

            migrationBuilder.DropColumn(
                name: "employee_id",
                table: "book_issues");

            migrationBuilder.DropColumn(
                name: "employee_type",
                table: "book_issues");

            migrationBuilder.DropColumn(
                name: "library_book_copy_id",
                table: "book_issues");

            migrationBuilder.DropColumn(
                name: "renewals",
                table: "book_issues");

            migrationBuilder.AlterColumn<string>(
                name: "registration_number",
                table: "vehicles",
                type: "character varying(500)",
                maxLength: 500,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(20)",
                oldMaxLength: 20);

            migrationBuilder.AlterColumn<string>(
                name: "gps_device_id",
                table: "vehicles",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(64)",
                oldMaxLength: 64,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "name",
                table: "transport_stops",
                type: "character varying(500)",
                maxLength: 500,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(120)",
                oldMaxLength: 120);

            migrationBuilder.AlterColumn<decimal>(
                name: "longitude",
                table: "transport_stops",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: true,
                oldClrType: typeof(decimal),
                oldType: "numeric(10,7)",
                oldPrecision: 10,
                oldScale: 7,
                oldNullable: true);

            migrationBuilder.AlterColumn<decimal>(
                name: "latitude",
                table: "transport_stops",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: true,
                oldClrType: typeof(decimal),
                oldType: "numeric(10,7)",
                oldPrecision: 10,
                oldScale: 7,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "title",
                table: "library_books",
                type: "character varying(500)",
                maxLength: 500,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(300)",
                oldMaxLength: 300);

            migrationBuilder.AlterColumn<string>(
                name: "isbn",
                table: "library_books",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(20)",
                oldMaxLength: 20,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "category",
                table: "library_books",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(80)",
                oldMaxLength: 80,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "author",
                table: "library_books",
                type: "character varying(500)",
                maxLength: 500,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(200)",
                oldMaxLength: 200);

            migrationBuilder.AlterColumn<string>(
                name: "condition",
                table: "book_returns",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(200)",
                oldMaxLength: 200,
                oldNullable: true);

            migrationBuilder.AlterColumn<Guid>(
                name: "borrower_user_id",
                table: "book_issues",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
                oldClrType: typeof(Guid),
                oldType: "uuid",
                oldNullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_transport_stops_transport_route_id",
                table: "transport_stops",
                column: "transport_route_id");

            migrationBuilder.CreateIndex(
                name: "ix_student_transport_mappings_transport_stop_id",
                table: "student_transport_mappings",
                column: "transport_stop_id");

            migrationBuilder.CreateIndex(
                name: "ix_book_returns_book_issue_id",
                table: "book_returns",
                column: "book_issue_id");
        }
    }
}

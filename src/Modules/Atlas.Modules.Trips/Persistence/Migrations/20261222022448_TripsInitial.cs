using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Atlas.Modules.Trips.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class TripsInitial : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "trips");

            migrationBuilder.CreateTable(
                name: "trips",
                schema: "trips",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    owner_id = table.Column<Guid>(type: "uuid", nullable: false),
                    title = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    start_date = table.Column<DateOnly>(type: "date", nullable: false),
                    end_date = table.Column<DateOnly>(type: "date", nullable: false),
                    time_zone = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    currency = table.Column<string>(type: "character(3)", fixedLength: true, maxLength: 3, nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    notes = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_trips", x => x.id);
                    table.CheckConstraint("ck_trips_currency", "currency ~ '^[A-Z]{3}$'");
                    table.CheckConstraint("ck_trips_dates", "end_date >= start_date AND end_date - start_date < 90");
                    table.CheckConstraint("ck_trips_status", "status IN ('Planning','Booked','Cancelled')");
                });

            migrationBuilder.CreateTable(
                name: "itinerary_days",
                schema: "trips",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    trip_id = table.Column<Guid>(type: "uuid", nullable: false),
                    date = table.Column<DateOnly>(type: "date", nullable: false),
                    title = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    notes = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_itinerary_days", x => x.id);
                    table.ForeignKey(
                        name: "fk_itinerary_days_trips_trip_id",
                        column: x => x.trip_id,
                        principalSchema: "trips",
                        principalTable: "trips",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "packing_items",
                schema: "trips",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    trip_id = table.Column<Guid>(type: "uuid", nullable: false),
                    text = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    category = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    is_packed = table.Column<bool>(type: "boolean", nullable: false),
                    position = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_packing_items", x => x.id);
                    table.ForeignKey(
                        name: "fk_packing_items_trips_trip_id",
                        column: x => x.trip_id,
                        principalSchema: "trips",
                        principalTable: "trips",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "reminders",
                schema: "trips",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    trip_id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    remind_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    text = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    sent_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_reminders", x => x.id);
                    table.ForeignKey(
                        name: "fk_reminders_trips_trip_id",
                        column: x => x.trip_id,
                        principalSchema: "trips",
                        principalTable: "trips",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "stays",
                schema: "trips",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    trip_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    address = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    check_in = table.Column<DateOnly>(type: "date", nullable: false),
                    check_out = table.Column<DateOnly>(type: "date", nullable: false),
                    booking_reference = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    notes = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_stays", x => x.id);
                    table.CheckConstraint("ck_stays_dates", "check_out > check_in");
                    table.ForeignKey(
                        name: "fk_stays_trips_trip_id",
                        column: x => x.trip_id,
                        principalSchema: "trips",
                        principalTable: "trips",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "transport_legs",
                schema: "trips",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    trip_id = table.Column<Guid>(type: "uuid", nullable: false),
                    mode = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    from_place = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    to_place = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    depart_local = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    arrive_local = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    carrier = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    booking_reference = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    notes = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_transport_legs", x => x.id);
                    table.CheckConstraint("ck_transport_legs_mode", "mode IN ('flight','train','bus','car','ferry','other')");
                    table.ForeignKey(
                        name: "fk_transport_legs_trips_trip_id",
                        column: x => x.trip_id,
                        principalSchema: "trips",
                        principalTable: "trips",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "trip_documents",
                schema: "trips",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    trip_id = table.Column<Guid>(type: "uuid", nullable: false),
                    uploaded_by = table.Column<Guid>(type: "uuid", nullable: false),
                    blob_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    file_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    content_type = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    size_bytes = table.Column<long>(type: "bigint", nullable: false),
                    kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_trip_documents", x => x.id);
                    table.CheckConstraint("ck_trip_documents_kind", "kind IN ('ticket','booking','insurance','visa','identity','other')");
                    table.CheckConstraint("ck_trip_documents_size", "size_bytes > 0 AND size_bytes <= 10485760");
                    table.ForeignKey(
                        name: "fk_trip_documents_trips_trip_id",
                        column: x => x.trip_id,
                        principalSchema: "trips",
                        principalTable: "trips",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "trip_members",
                schema: "trips",
                columns: table => new
                {
                    trip_id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    role = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    joined_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_trip_members", x => new { x.trip_id, x.user_id });
                    table.CheckConstraint("ck_trip_members_role", "role IN ('Owner','Editor','Viewer')");
                    table.ForeignKey(
                        name: "fk_trip_members_trips_trip_id",
                        column: x => x.trip_id,
                        principalSchema: "trips",
                        principalTable: "trips",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "trip_stops",
                schema: "trips",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    trip_id = table.Column<Guid>(type: "uuid", nullable: false),
                    destination_slug = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: true),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    country = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    latitude = table.Column<double>(type: "double precision", nullable: true),
                    longitude = table.Column<double>(type: "double precision", nullable: true),
                    arrive_on = table.Column<DateOnly>(type: "date", nullable: true),
                    depart_on = table.Column<DateOnly>(type: "date", nullable: true),
                    position = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_trip_stops", x => x.id);
                    table.CheckConstraint("ck_trip_stops_coordinates", "(latitude IS NULL) = (longitude IS NULL)");
                    table.CheckConstraint("ck_trip_stops_dates", "depart_on IS NULL OR arrive_on IS NULL OR depart_on >= arrive_on");
                    table.ForeignKey(
                        name: "fk_trip_stops_trips_trip_id",
                        column: x => x.trip_id,
                        principalSchema: "trips",
                        principalTable: "trips",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "activities",
                schema: "trips",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    trip_id = table.Column<Guid>(type: "uuid", nullable: false),
                    day_id = table.Column<Guid>(type: "uuid", nullable: false),
                    title = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    start_time = table.Column<TimeOnly>(type: "time without time zone", nullable: true),
                    end_time = table.Column<TimeOnly>(type: "time without time zone", nullable: true),
                    place = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    estimated_cost = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: true),
                    booking_reference = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    notes = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    position = table.Column<int>(type: "integer", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_activities", x => x.id);
                    table.CheckConstraint("ck_activities_cost", "estimated_cost IS NULL OR estimated_cost >= 0");
                    table.CheckConstraint("ck_activities_kind", "kind IN ('sight','food','experience','travel','rest','other')");
                    table.ForeignKey(
                        name: "fk_activities_days_day_id",
                        column: x => x.day_id,
                        principalSchema: "trips",
                        principalTable: "itinerary_days",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_activities_trips_trip_id",
                        column: x => x.trip_id,
                        principalSchema: "trips",
                        principalTable: "trips",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_activities_day_id_position",
                schema: "trips",
                table: "activities",
                columns: new[] { "day_id", "position" });

            migrationBuilder.CreateIndex(
                name: "ix_activities_trip_id",
                schema: "trips",
                table: "activities",
                column: "trip_id");

            migrationBuilder.CreateIndex(
                name: "ix_itinerary_days_trip_id",
                schema: "trips",
                table: "itinerary_days",
                column: "trip_id");

            migrationBuilder.CreateIndex(
                name: "ix_packing_items_trip_id_position",
                schema: "trips",
                table: "packing_items",
                columns: new[] { "trip_id", "position" });

            migrationBuilder.CreateIndex(
                name: "ix_reminders_due",
                schema: "trips",
                table: "reminders",
                column: "remind_at",
                filter: "sent_at IS NULL");

            migrationBuilder.CreateIndex(
                name: "ix_reminders_trip_id_remind_at",
                schema: "trips",
                table: "reminders",
                columns: new[] { "trip_id", "remind_at" });

            migrationBuilder.CreateIndex(
                name: "ix_reminders_user_id",
                schema: "trips",
                table: "reminders",
                column: "user_id");

            migrationBuilder.CreateIndex(
                name: "ix_stays_trip_id_check_in",
                schema: "trips",
                table: "stays",
                columns: new[] { "trip_id", "check_in" });

            migrationBuilder.CreateIndex(
                name: "ix_transport_legs_trip_id_depart_local",
                schema: "trips",
                table: "transport_legs",
                columns: new[] { "trip_id", "depart_local" });

            migrationBuilder.CreateIndex(
                name: "ix_trip_documents_blob_name",
                schema: "trips",
                table: "trip_documents",
                column: "blob_name",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_trip_documents_trip_id_created_at",
                schema: "trips",
                table: "trip_documents",
                columns: new[] { "trip_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ix_trip_documents_uploaded_by",
                schema: "trips",
                table: "trip_documents",
                column: "uploaded_by");

            migrationBuilder.CreateIndex(
                name: "ix_trip_members_user_id",
                schema: "trips",
                table: "trip_members",
                column: "user_id");

            migrationBuilder.CreateIndex(
                name: "ux_trip_members_one_owner",
                schema: "trips",
                table: "trip_members",
                column: "trip_id",
                unique: true,
                filter: "role = 'Owner'");

            migrationBuilder.CreateIndex(
                name: "ix_trip_stops_trip_id_position",
                schema: "trips",
                table: "trip_stops",
                columns: new[] { "trip_id", "position" });

            migrationBuilder.CreateIndex(
                name: "ix_trips_owner_id_start_date",
                schema: "trips",
                table: "trips",
                columns: new[] { "owner_id", "start_date" });

            // One row per date. DEFERRABLE because moving a trip by N days rewrites dates that collide with each other
            // part-way through the update; the check runs once, at commit. EF cannot express this, so it lives here.
            migrationBuilder.Sql("""
                ALTER TABLE trips.itinerary_days
                ADD CONSTRAINT ux_itinerary_days_trip_date UNIQUE (trip_id, date) DEFERRABLE INITIALLY DEFERRED;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "activities",
                schema: "trips");

            migrationBuilder.DropTable(
                name: "packing_items",
                schema: "trips");

            migrationBuilder.DropTable(
                name: "reminders",
                schema: "trips");

            migrationBuilder.DropTable(
                name: "stays",
                schema: "trips");

            migrationBuilder.DropTable(
                name: "transport_legs",
                schema: "trips");

            migrationBuilder.DropTable(
                name: "trip_documents",
                schema: "trips");

            migrationBuilder.DropTable(
                name: "trip_members",
                schema: "trips");

            migrationBuilder.DropTable(
                name: "trip_stops",
                schema: "trips");

            migrationBuilder.DropTable(
                name: "itinerary_days",
                schema: "trips");

            migrationBuilder.DropTable(
                name: "trips",
                schema: "trips");
        }
    }
}

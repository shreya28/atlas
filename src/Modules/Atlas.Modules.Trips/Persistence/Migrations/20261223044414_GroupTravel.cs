using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Atlas.Modules.Trips.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class GroupTravel : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "is_shared",
                schema: "trips",
                table: "trip_documents",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<uint>(
                name: "xmin",
                schema: "trips",
                table: "transport_legs",
                type: "xid",
                rowVersion: true,
                nullable: false,
                defaultValue: 0u);

            migrationBuilder.AddColumn<uint>(
                name: "xmin",
                schema: "trips",
                table: "stays",
                type: "xid",
                rowVersion: true,
                nullable: false,
                defaultValue: 0u);

            migrationBuilder.AddColumn<uint>(
                name: "xmin",
                schema: "trips",
                table: "itinerary_days",
                type: "xid",
                rowVersion: true,
                nullable: false,
                defaultValue: 0u);

            migrationBuilder.CreateTable(
                name: "trip_ideas",
                schema: "trips",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    trip_id = table.Column<Guid>(type: "uuid", nullable: false),
                    suggested_by = table.Column<Guid>(type: "uuid", nullable: false),
                    title = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    place = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    planned_on = table.Column<DateOnly>(type: "date", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_trip_ideas", x => x.id);
                    table.CheckConstraint("ck_trip_ideas_kind", "kind IN ('sight','food','experience','travel','rest','other')");
                    table.ForeignKey(
                        name: "fk_trip_ideas_trips_trip_id",
                        column: x => x.trip_id,
                        principalSchema: "trips",
                        principalTable: "trips",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "trip_invitations",
                schema: "trips",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    trip_id = table.Column<Guid>(type: "uuid", nullable: false),
                    email = table.Column<string>(type: "character varying(254)", maxLength: 254, nullable: false),
                    role = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    invited_by = table.Column<Guid>(type: "uuid", nullable: false),
                    status = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_trip_invitations", x => x.id);
                    table.CheckConstraint("ck_trip_invitations_role", "role IN ('Editor','Viewer')");
                    table.CheckConstraint("ck_trip_invitations_status", "status IN ('Pending','Accepted','Declined','Revoked')");
                    table.ForeignKey(
                        name: "fk_trip_invitations_trips_trip_id",
                        column: x => x.trip_id,
                        principalSchema: "trips",
                        principalTable: "trips",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "trip_messages",
                schema: "trips",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    trip_id = table.Column<Guid>(type: "uuid", nullable: false),
                    author_id = table.Column<Guid>(type: "uuid", nullable: false),
                    text = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_trip_messages", x => x.id);
                    table.ForeignKey(
                        name: "fk_trip_messages_trips_trip_id",
                        column: x => x.trip_id,
                        principalSchema: "trips",
                        principalTable: "trips",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "idea_votes",
                schema: "trips",
                columns: table => new
                {
                    idea_id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    value = table.Column<short>(type: "smallint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_idea_votes", x => new { x.idea_id, x.user_id });
                    table.CheckConstraint("ck_idea_votes_value", "value IN (-1, 1)");
                    table.ForeignKey(
                        name: "fk_idea_votes_trip_ideas_idea_id",
                        column: x => x.idea_id,
                        principalSchema: "trips",
                        principalTable: "trip_ideas",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_idea_votes_user_id",
                schema: "trips",
                table: "idea_votes",
                column: "user_id");

            migrationBuilder.CreateIndex(
                name: "ix_trip_ideas_suggested_by",
                schema: "trips",
                table: "trip_ideas",
                column: "suggested_by");

            migrationBuilder.CreateIndex(
                name: "ix_trip_ideas_trip_id",
                schema: "trips",
                table: "trip_ideas",
                column: "trip_id");

            migrationBuilder.CreateIndex(
                name: "ix_trip_invitations_created_at",
                schema: "trips",
                table: "trip_invitations",
                column: "created_at");

            migrationBuilder.CreateIndex(
                name: "ix_trip_invitations_email",
                schema: "trips",
                table: "trip_invitations",
                column: "email");

            migrationBuilder.CreateIndex(
                name: "ix_trip_invitations_invited_by_created_at",
                schema: "trips",
                table: "trip_invitations",
                columns: new[] { "invited_by", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ux_trip_invitations_open",
                schema: "trips",
                table: "trip_invitations",
                columns: new[] { "trip_id", "email" },
                unique: true,
                filter: "status = 'Pending'");

            migrationBuilder.CreateIndex(
                name: "ix_trip_messages_author_id",
                schema: "trips",
                table: "trip_messages",
                column: "author_id");

            migrationBuilder.CreateIndex(
                name: "ix_trip_messages_trip_id_created_at",
                schema: "trips",
                table: "trip_messages",
                columns: new[] { "trip_id", "created_at" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "idea_votes",
                schema: "trips");

            migrationBuilder.DropTable(
                name: "trip_invitations",
                schema: "trips");

            migrationBuilder.DropTable(
                name: "trip_messages",
                schema: "trips");

            migrationBuilder.DropTable(
                name: "trip_ideas",
                schema: "trips");

            migrationBuilder.DropColumn(
                name: "is_shared",
                schema: "trips",
                table: "trip_documents");

            migrationBuilder.DropColumn(
                name: "xmin",
                schema: "trips",
                table: "transport_legs");

            migrationBuilder.DropColumn(
                name: "xmin",
                schema: "trips",
                table: "stays");

            migrationBuilder.DropColumn(
                name: "xmin",
                schema: "trips",
                table: "itinerary_days");
        }
    }
}

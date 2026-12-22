using System;
using Microsoft.EntityFrameworkCore.Migrations;
using NetTopologySuite.Geometries;

#nullable disable

namespace Atlas.Modules.Destinations.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class MapAttractionsVisited : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "attractions",
                schema: "destinations",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    destination_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    description = table.Column<string>(type: "character varying(400)", maxLength: 400, nullable: true),
                    location = table.Column<Point>(type: "geography (point, 4326)", nullable: false),
                    wikidata_id = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    rank = table.Column<int>(type: "integer", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_attractions", x => x.id);
                    table.CheckConstraint("ck_attractions_kind", "kind IN ('museum', 'worship', 'historic', 'nature', 'landmark')");
                    table.ForeignKey(
                        name: "fk_attractions_destinations_destination_id",
                        column: x => x.destination_id,
                        principalSchema: "destinations",
                        principalTable: "destinations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "visited_places",
                schema: "destinations",
                columns: table => new
                {
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    destination_id = table.Column<Guid>(type: "uuid", nullable: false),
                    year = table.Column<short>(type: "smallint", nullable: true),
                    marked_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_visited_places", x => new { x.user_id, x.destination_id });
                    table.CheckConstraint("ck_visited_places_year", "year IS NULL OR year BETWEEN 1900 AND 2100");
                    table.ForeignKey(
                        name: "fk_visited_places_destinations_destination_id",
                        column: x => x.destination_id,
                        principalSchema: "destinations",
                        principalTable: "destinations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_attractions_destination_id",
                schema: "destinations",
                table: "attractions",
                column: "destination_id");

            migrationBuilder.CreateIndex(
                name: "ix_attractions_location",
                schema: "destinations",
                table: "attractions",
                column: "location")
                .Annotation("Npgsql:IndexMethod", "gist");

            migrationBuilder.CreateIndex(
                name: "ix_attractions_wikidata_id",
                schema: "destinations",
                table: "attractions",
                column: "wikidata_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_visited_places_destination_id",
                schema: "destinations",
                table: "visited_places",
                column: "destination_id");

            migrationBuilder.CreateIndex(
                name: "ix_visited_places_user_id_marked_at",
                schema: "destinations",
                table: "visited_places",
                columns: new[] { "user_id", "marked_at" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "attractions",
                schema: "destinations");

            migrationBuilder.DropTable(
                name: "visited_places",
                schema: "destinations");
        }
    }
}

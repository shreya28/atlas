using System;
using Microsoft.EntityFrameworkCore.Migrations;
using NetTopologySuite.Geometries;
using NpgsqlTypes;

#nullable disable

namespace Atlas.Modules.Destinations.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class InitialDestinations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "destinations");

            migrationBuilder.AlterDatabase()
                .Annotation("Npgsql:PostgresExtension:pg_trgm", ",,")
                .Annotation("Npgsql:PostgresExtension:postgis", ",,");

            migrationBuilder.CreateTable(
                name: "collections",
                schema: "destinations",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    owner_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    description = table.Column<string>(type: "character varying(280)", maxLength: 280, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_collections", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "countries",
                schema: "destinations",
                columns: table => new
                {
                    code = table.Column<string>(type: "character(2)", fixedLength: true, maxLength: 2, nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    continent = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: true),
                    wikidata_id = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_countries", x => x.code);
                    table.CheckConstraint("ck_countries_code", "code ~ '^[A-Z]{2}$'");
                });

            migrationBuilder.CreateTable(
                name: "destinations",
                schema: "destinations",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    slug = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    country_code = table.Column<string>(type: "character(2)", fixedLength: true, maxLength: 2, nullable: false),
                    location = table.Column<Point>(type: "geography (point, 4326)", nullable: false),
                    summary = table.Column<string>(type: "character varying(400)", maxLength: 400, nullable: false),
                    best_months = table.Column<short[]>(type: "smallint[]", nullable: false),
                    budget_level = table.Column<short>(type: "smallint", nullable: false),
                    styles = table.Column<string[]>(type: "text[]", nullable: false),
                    wikidata_id = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    search_name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    search_keywords = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    search_vector = table.Column<NpgsqlTsVector>(type: "tsvector", nullable: true, computedColumnSql: "setweight(to_tsvector('simple', search_name), 'A') || setweight(to_tsvector('simple', search_keywords), 'B') || setweight(to_tsvector('english', summary), 'C')", stored: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_destinations", x => x.id);
                    table.CheckConstraint("ck_destinations_best_months", "best_months <@ ARRAY[1,2,3,4,5,6,7,8,9,10,11,12]::smallint[]");
                    table.CheckConstraint("ck_destinations_budget_level", "budget_level BETWEEN 1 AND 4");
                    table.CheckConstraint("ck_destinations_slug", "slug ~ '^[a-z0-9]+(-[a-z0-9]+)*$'");
                    table.ForeignKey(
                        name: "fk_destinations_countries_country_code",
                        column: x => x.country_code,
                        principalSchema: "destinations",
                        principalTable: "countries",
                        principalColumn: "code",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "collection_items",
                schema: "destinations",
                columns: table => new
                {
                    collection_id = table.Column<Guid>(type: "uuid", nullable: false),
                    destination_id = table.Column<Guid>(type: "uuid", nullable: false),
                    position = table.Column<int>(type: "integer", nullable: false),
                    added_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_collection_items", x => new { x.collection_id, x.destination_id });
                    table.ForeignKey(
                        name: "fk_collection_items_collections_collection_id",
                        column: x => x.collection_id,
                        principalSchema: "destinations",
                        principalTable: "collections",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_collection_items_destinations_destination_id",
                        column: x => x.destination_id,
                        principalSchema: "destinations",
                        principalTable: "destinations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "saved_places",
                schema: "destinations",
                columns: table => new
                {
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    destination_id = table.Column<Guid>(type: "uuid", nullable: false),
                    saved_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_saved_places", x => new { x.user_id, x.destination_id });
                    table.ForeignKey(
                        name: "fk_saved_places_destinations_destination_id",
                        column: x => x.destination_id,
                        principalSchema: "destinations",
                        principalTable: "destinations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_collection_items_destination_id",
                schema: "destinations",
                table: "collection_items",
                column: "destination_id");

            migrationBuilder.CreateIndex(
                name: "ix_collections_owner_id_updated_at",
                schema: "destinations",
                table: "collections",
                columns: new[] { "owner_id", "updated_at" });

            migrationBuilder.CreateIndex(
                name: "ix_destinations_best_months",
                schema: "destinations",
                table: "destinations",
                column: "best_months")
                .Annotation("Npgsql:IndexMethod", "gin");

            migrationBuilder.CreateIndex(
                name: "ix_destinations_budget_level",
                schema: "destinations",
                table: "destinations",
                column: "budget_level");

            migrationBuilder.CreateIndex(
                name: "ix_destinations_country_code",
                schema: "destinations",
                table: "destinations",
                column: "country_code");

            migrationBuilder.CreateIndex(
                name: "ix_destinations_location",
                schema: "destinations",
                table: "destinations",
                column: "location")
                .Annotation("Npgsql:IndexMethod", "gist");

            migrationBuilder.CreateIndex(
                name: "ix_destinations_search_name",
                schema: "destinations",
                table: "destinations",
                column: "search_name")
                .Annotation("Npgsql:IndexMethod", "gin")
                .Annotation("Npgsql:IndexOperators", new[] { "gin_trgm_ops" });

            migrationBuilder.CreateIndex(
                name: "ix_destinations_search_vector",
                schema: "destinations",
                table: "destinations",
                column: "search_vector")
                .Annotation("Npgsql:IndexMethod", "gin");

            migrationBuilder.CreateIndex(
                name: "ix_destinations_slug",
                schema: "destinations",
                table: "destinations",
                column: "slug",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_destinations_styles",
                schema: "destinations",
                table: "destinations",
                column: "styles")
                .Annotation("Npgsql:IndexMethod", "gin");

            migrationBuilder.CreateIndex(
                name: "ix_saved_places_destination_id",
                schema: "destinations",
                table: "saved_places",
                column: "destination_id");

            migrationBuilder.CreateIndex(
                name: "ix_saved_places_user_id_saved_at",
                schema: "destinations",
                table: "saved_places",
                columns: new[] { "user_id", "saved_at" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "collection_items",
                schema: "destinations");

            migrationBuilder.DropTable(
                name: "saved_places",
                schema: "destinations");

            migrationBuilder.DropTable(
                name: "collections",
                schema: "destinations");

            migrationBuilder.DropTable(
                name: "destinations",
                schema: "destinations");

            migrationBuilder.DropTable(
                name: "countries",
                schema: "destinations");
        }
    }
}

using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Atlas.Modules.Memories.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class InitialMemories : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "memories");

            migrationBuilder.CreateTable(
                name: "albums",
                schema: "memories",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    owner_id = table.Column<Guid>(type: "uuid", nullable: false),
                    trip_id = table.Column<Guid>(type: "uuid", nullable: true),
                    title = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    visibility = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_albums", x => x.id);
                    table.CheckConstraint("ck_albums_shared", "visibility <> 'Trip' OR trip_id IS NOT NULL");
                });

            migrationBuilder.CreateTable(
                name: "journals",
                schema: "memories",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    owner_id = table.Column<Guid>(type: "uuid", nullable: false),
                    trip_id = table.Column<Guid>(type: "uuid", nullable: true),
                    title = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    visibility = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_journals", x => x.id);
                    table.CheckConstraint("ck_journals_shared", "visibility <> 'Trip' OR trip_id IS NOT NULL");
                });

            migrationBuilder.CreateTable(
                name: "journal_entries",
                schema: "memories",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    journal_id = table.Column<Guid>(type: "uuid", nullable: false),
                    title = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: true),
                    body = table.Column<string>(type: "character varying(20000)", maxLength: 20000, nullable: false),
                    happened_on = table.Column<DateOnly>(type: "date", nullable: false),
                    place_name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_journal_entries", x => x.id);
                    table.ForeignKey(
                        name: "fk_journal_entries_journals_journal_id",
                        column: x => x.journal_id,
                        principalSchema: "memories",
                        principalTable: "journals",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "media",
                schema: "memories",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    owner_id = table.Column<Guid>(type: "uuid", nullable: false),
                    trip_id = table.Column<Guid>(type: "uuid", nullable: true),
                    entry_id = table.Column<Guid>(type: "uuid", nullable: true),
                    kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    size_bytes = table.Column<long>(type: "bigint", nullable: false),
                    width = table.Column<int>(type: "integer", nullable: false),
                    height = table.Column<int>(type: "integer", nullable: false),
                    duration_seconds = table.Column<int>(type: "integer", nullable: true),
                    taken_on = table.Column<DateOnly>(type: "date", nullable: false),
                    caption = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    place_name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    latitude = table.Column<double>(type: "double precision", nullable: true),
                    longitude = table.Column<double>(type: "double precision", nullable: true),
                    request_key = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_media", x => x.id);
                    table.CheckConstraint("ck_media_location", "(latitude IS NULL) = (longitude IS NULL)");
                    table.ForeignKey(
                        name: "fk_media_journal_entries_entry_id",
                        column: x => x.entry_id,
                        principalSchema: "memories",
                        principalTable: "journal_entries",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "album_items",
                schema: "memories",
                columns: table => new
                {
                    album_id = table.Column<Guid>(type: "uuid", nullable: false),
                    media_id = table.Column<Guid>(type: "uuid", nullable: false),
                    added_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_album_items", x => new { x.album_id, x.media_id });
                    table.ForeignKey(
                        name: "fk_album_items_albums_album_id",
                        column: x => x.album_id,
                        principalSchema: "memories",
                        principalTable: "albums",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_album_items_media_media_id",
                        column: x => x.media_id,
                        principalSchema: "memories",
                        principalTable: "media",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_album_items_media_id",
                schema: "memories",
                table: "album_items",
                column: "media_id");

            migrationBuilder.CreateIndex(
                name: "ix_albums_owner_id",
                schema: "memories",
                table: "albums",
                column: "owner_id");

            migrationBuilder.CreateIndex(
                name: "ix_albums_trip_id",
                schema: "memories",
                table: "albums",
                column: "trip_id");

            migrationBuilder.CreateIndex(
                name: "ix_journal_entries_journal_id_happened_on",
                schema: "memories",
                table: "journal_entries",
                columns: new[] { "journal_id", "happened_on" });

            migrationBuilder.CreateIndex(
                name: "ix_journals_owner_id",
                schema: "memories",
                table: "journals",
                column: "owner_id");

            migrationBuilder.CreateIndex(
                name: "ix_journals_trip_id",
                schema: "memories",
                table: "journals",
                column: "trip_id");

            migrationBuilder.CreateIndex(
                name: "ix_media_entry_id",
                schema: "memories",
                table: "media",
                column: "entry_id");

            migrationBuilder.CreateIndex(
                name: "ix_media_owner_id_taken_on_id",
                schema: "memories",
                table: "media",
                columns: new[] { "owner_id", "taken_on", "id" },
                descending: new[] { false, true, true });

            migrationBuilder.CreateIndex(
                name: "ix_media_trip_id",
                schema: "memories",
                table: "media",
                column: "trip_id");

            migrationBuilder.CreateIndex(
                name: "ux_media_request_key",
                schema: "memories",
                table: "media",
                columns: new[] { "owner_id", "request_key" },
                unique: true,
                filter: "request_key IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "album_items",
                schema: "memories");

            migrationBuilder.DropTable(
                name: "albums",
                schema: "memories");

            migrationBuilder.DropTable(
                name: "media",
                schema: "memories");

            migrationBuilder.DropTable(
                name: "journal_entries",
                schema: "memories");

            migrationBuilder.DropTable(
                name: "journals",
                schema: "memories");
        }
    }
}

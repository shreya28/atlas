using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Atlas.Modules.Planner.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class TripAssistant : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "steps",
                schema: "planner",
                table: "plans",
                type: "jsonb",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "assistant_messages",
                schema: "planner",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    trip_id = table.Column<Guid>(type: "uuid", nullable: false),
                    from_person = table.Column<bool>(type: "boolean", nullable: false),
                    text = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    sources = table.Column<string>(type: "jsonb", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_assistant_messages", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "assistant_proposals",
                schema: "planner",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    message_id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    trip_id = table.Column<Guid>(type: "uuid", nullable: false),
                    position = table.Column<int>(type: "integer", nullable: false),
                    item_id = table.Column<Guid>(type: "uuid", nullable: true),
                    item_version = table.Column<long>(type: "bigint", nullable: true),
                    before = table.Column<string>(type: "jsonb", nullable: true),
                    after = table.Column<string>(type: "jsonb", nullable: true),
                    status = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    decided_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_assistant_proposals", x => x.id);
                    table.CheckConstraint("ck_assistant_proposals_shape", "(item_id IS NULL) = (before IS NULL) AND (item_id IS NULL) = (item_version IS NULL) AND (before IS NOT NULL OR after IS NOT NULL)");
                    table.CheckConstraint("ck_assistant_proposals_status", "status IN ('pending','applied','dismissed','failed')");
                    table.ForeignKey(
                        name: "fk_assistant_proposals_assistant_messages_message_id",
                        column: x => x.message_id,
                        principalSchema: "planner",
                        principalTable: "assistant_messages",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_assistant_messages_trip_id",
                schema: "planner",
                table: "assistant_messages",
                column: "trip_id");

            migrationBuilder.CreateIndex(
                name: "ix_assistant_messages_user_id_trip_id_created_at",
                schema: "planner",
                table: "assistant_messages",
                columns: new[] { "user_id", "trip_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ix_assistant_proposals_message_id",
                schema: "planner",
                table: "assistant_proposals",
                column: "message_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "assistant_proposals",
                schema: "planner");

            migrationBuilder.DropTable(
                name: "assistant_messages",
                schema: "planner");

            migrationBuilder.DropColumn(
                name: "steps",
                schema: "planner",
                table: "plans");
        }
    }
}

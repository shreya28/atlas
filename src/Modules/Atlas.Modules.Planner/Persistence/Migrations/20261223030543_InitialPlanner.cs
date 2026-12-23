using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Atlas.Modules.Planner.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class InitialPlanner : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "planner");

            migrationBuilder.CreateTable(
                name: "ai_consents",
                schema: "planner",
                columns: table => new
                {
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    feature = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    notice_version = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    accepted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    withdrawn_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_ai_consents", x => new { x.user_id, x.feature });
                });

            migrationBuilder.CreateTable(
                name: "ai_uses",
                schema: "planner",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    task = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    outcome = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    provider = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    model = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    was_fallback = table.Column<bool>(type: "boolean", nullable: false),
                    latency_ms = table.Column<long>(type: "bigint", nullable: true),
                    input_tokens = table.Column<long>(type: "bigint", nullable: true),
                    output_tokens = table.Column<long>(type: "bigint", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_ai_uses", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "plans",
                schema: "planner",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    destination_slug = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    destination_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    country_name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    start_date = table.Column<DateOnly>(type: "date", nullable: false),
                    day_count = table.Column<int>(type: "integer", nullable: false),
                    travellers = table.Column<int>(type: "integer", nullable: false),
                    budget = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: true),
                    currency = table.Column<string>(type: "character(3)", fixedLength: true, maxLength: 3, nullable: false),
                    pace = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    interests = table.Column<string[]>(type: "text[]", nullable: false),
                    notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    current_revision = table.Column<int>(type: "integer", nullable: false),
                    saved_trip_id = table.Column<Guid>(type: "uuid", nullable: true),
                    saved_revision = table.Column<int>(type: "integer", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_plans", x => x.id);
                    table.CheckConstraint("ck_plans_budget", "budget IS NULL OR budget > 0");
                    table.CheckConstraint("ck_plans_currency", "currency ~ '^[A-Z]{3}$'");
                    table.CheckConstraint("ck_plans_days", "day_count BETWEEN 1 AND 14");
                    table.CheckConstraint("ck_plans_pace", "pace IN ('relaxed','balanced','full')");
                    table.CheckConstraint("ck_plans_travellers", "travellers BETWEEN 1 AND 20");
                });

            migrationBuilder.CreateTable(
                name: "plan_messages",
                schema: "planner",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    plan_id = table.Column<Guid>(type: "uuid", nullable: false),
                    from_person = table.Column<bool>(type: "boolean", nullable: false),
                    text = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_plan_messages", x => x.id);
                    table.ForeignKey(
                        name: "fk_plan_messages_plans_plan_id",
                        column: x => x.plan_id,
                        principalSchema: "planner",
                        principalTable: "plans",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "plan_revisions",
                schema: "planner",
                columns: table => new
                {
                    plan_id = table.Column<Guid>(type: "uuid", nullable: false),
                    number = table.Column<int>(type: "integer", nullable: false),
                    source = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    schema_version = table.Column<int>(type: "integer", nullable: false),
                    payload = table.Column<string>(type: "jsonb", nullable: false),
                    restored_from = table.Column<int>(type: "integer", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_plan_revisions", x => new { x.plan_id, x.number });
                    table.CheckConstraint("ck_plan_revisions_source", "source IN ('ai','catalogue','person','undo')");
                    table.ForeignKey(
                        name: "fk_plan_revisions_plans_plan_id",
                        column: x => x.plan_id,
                        principalSchema: "planner",
                        principalTable: "plans",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_ai_uses_user_id_at",
                schema: "planner",
                table: "ai_uses",
                columns: new[] { "user_id", "at" });

            migrationBuilder.CreateIndex(
                name: "ix_plan_messages_plan_id_created_at",
                schema: "planner",
                table: "plan_messages",
                columns: new[] { "plan_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ix_plans_user_id_updated_at",
                schema: "planner",
                table: "plans",
                columns: new[] { "user_id", "updated_at" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ai_consents",
                schema: "planner");

            migrationBuilder.DropTable(
                name: "ai_uses",
                schema: "planner");

            migrationBuilder.DropTable(
                name: "plan_messages",
                schema: "planner");

            migrationBuilder.DropTable(
                name: "plan_revisions",
                schema: "planner");

            migrationBuilder.DropTable(
                name: "plans",
                schema: "planner");
        }
    }
}

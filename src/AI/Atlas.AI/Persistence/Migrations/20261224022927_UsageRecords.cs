using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Atlas.AI.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class UsageRecords : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "evaluation_results",
                schema: "ai",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    run_id = table.Column<Guid>(type: "uuid", nullable: false),
                    suite = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    scenario = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    provider = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    model = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    outcome = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    latency_ms = table.Column<long>(type: "bigint", nullable: false),
                    scores = table.Column<string>(type: "jsonb", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_evaluation_results", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "usage_records",
                schema: "ai",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    request_id = table.Column<Guid>(type: "uuid", nullable: false),
                    at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    task = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    feature = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    provider = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    model = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    outcome = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    latency_ms = table.Column<long>(type: "bigint", nullable: false),
                    input_tokens = table.Column<long>(type: "bigint", nullable: true),
                    output_tokens = table.Column<long>(type: "bigint", nullable: true),
                    cost_usd = table.Column<decimal>(type: "numeric(19,10)", precision: 19, scale: 10, nullable: true),
                    is_final = table.Column<bool>(type: "boolean", nullable: false),
                    was_fallback = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_usage_records", x => x.id);
                    table.CheckConstraint("ck_usage_records_amounts", "latency_ms >= 0 AND input_tokens >= 0 AND output_tokens >= 0 AND cost_usd >= 0");
                    table.CheckConstraint("ck_usage_records_model", "(provider IS NULL) = (model IS NULL)");
                });

            migrationBuilder.CreateIndex(
                name: "ix_evaluation_results_run_id_scenario",
                schema: "ai",
                table: "evaluation_results",
                columns: new[] { "run_id", "scenario" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_evaluation_results_suite_at",
                schema: "ai",
                table: "evaluation_results",
                columns: new[] { "suite", "at" });

            migrationBuilder.CreateIndex(
                name: "ix_usage_records_at",
                schema: "ai",
                table: "usage_records",
                column: "at");

            migrationBuilder.CreateIndex(
                name: "ix_usage_records_one_final_per_request",
                schema: "ai",
                table: "usage_records",
                column: "request_id",
                unique: true,
                filter: "is_final");

            migrationBuilder.CreateIndex(
                name: "ix_usage_records_request_id",
                schema: "ai",
                table: "usage_records",
                column: "request_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "evaluation_results",
                schema: "ai");

            migrationBuilder.DropTable(
                name: "usage_records",
                schema: "ai");
        }
    }
}

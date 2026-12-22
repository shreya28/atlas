using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Atlas.AI.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AiInitial : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "ai");

            migrationBuilder.CreateTable(
                name: "model_registry",
                schema: "ai",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    provider = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    model_id = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    context_window = table.Column<int>(type: "integer", nullable: false),
                    structured_output = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    function_calling = table.Column<bool>(type: "boolean", nullable: false),
                    vision = table.Column<bool>(type: "boolean", nullable: false),
                    embedding_dimension = table.Column<int>(type: "integer", nullable: true),
                    free_tier_eligible = table.Column<bool>(type: "boolean", nullable: false),
                    requests_per_minute = table.Column<int>(type: "integer", nullable: true),
                    requests_per_day = table.Column<int>(type: "integer", nullable: true),
                    tokens_per_minute = table.Column<int>(type: "integer", nullable: true),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    last_verified = table.Column<DateOnly>(type: "date", nullable: true),
                    notes = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_model_registry", x => x.id);
                    table.CheckConstraint("ck_model_registry_context", "context_window >= 0");
                    table.CheckConstraint("ck_model_registry_embedding", "embedding_dimension IS NULL OR embedding_dimension > 0");
                    table.CheckConstraint("ck_model_registry_status", "status IN ('Active','Degraded','Disabled','Deprecated')");
                    table.CheckConstraint("ck_model_registry_structured_output", "structured_output IN ('None','JsonMode','NativeSchema')");
                });

            migrationBuilder.CreateIndex(
                name: "ix_model_registry_provider_model_id",
                schema: "ai",
                table: "model_registry",
                columns: new[] { "provider", "model_id" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "model_registry",
                schema: "ai");
        }
    }
}

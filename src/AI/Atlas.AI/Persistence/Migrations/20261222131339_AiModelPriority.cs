using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Atlas.AI.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AiModelPriority : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "priority",
                schema: "ai",
                table: "model_registry",
                type: "integer",
                nullable: false,
                defaultValue: 100);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "priority",
                schema: "ai",
                table: "model_registry");
        }
    }
}

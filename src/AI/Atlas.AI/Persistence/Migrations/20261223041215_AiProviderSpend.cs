using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Atlas.AI.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AiProviderSpend : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "provider_spend",
                schema: "ai",
                columns: table => new
                {
                    provider = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    month = table.Column<DateOnly>(type: "date", nullable: false),
                    spent_usd = table.Column<decimal>(type: "numeric(19,10)", precision: 19, scale: 10, nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_provider_spend", x => new { x.provider, x.month });
                    table.CheckConstraint("ck_provider_spend_amount", "spent_usd >= 0");
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "provider_spend",
                schema: "ai");
        }
    }
}

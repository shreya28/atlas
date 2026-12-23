using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Atlas.Modules.Expenses.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class InitialExpenses : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "expenses");

            migrationBuilder.CreateTable(
                name: "currency_rates",
                schema: "expenses",
                columns: table => new
                {
                    currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                    rate_date = table.Column<DateOnly>(type: "date", nullable: false),
                    per_euro = table.Column<decimal>(type: "numeric(24,12)", precision: 24, scale: 12, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_currency_rates", x => new { x.rate_date, x.currency });
                    table.CheckConstraint("ck_currency_rates", "per_euro > 0");
                });

            migrationBuilder.CreateTable(
                name: "trip_ledgers",
                schema: "expenses",
                columns: table => new
                {
                    trip_id = table.Column<Guid>(type: "uuid", nullable: false),
                    currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                    budget_total = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: true),
                    limits = table.Column<string>(type: "jsonb", nullable: false),
                    budget_version = table.Column<int>(type: "integer", nullable: false),
                    alerted_percent = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_trip_ledgers", x => x.trip_id);
                    table.CheckConstraint("ck_trip_ledgers_budget", "budget_total > 0");
                    table.CheckConstraint("ck_trip_ledgers_currency", "currency ~ '^[A-Z]{3}$'");
                });

            migrationBuilder.CreateTable(
                name: "expenses",
                schema: "expenses",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    trip_id = table.Column<Guid>(type: "uuid", nullable: false),
                    paid_by = table.Column<Guid>(type: "uuid", nullable: false),
                    added_by = table.Column<Guid>(type: "uuid", nullable: false),
                    description = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    category = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    spent_on = table.Column<DateOnly>(type: "date", nullable: false),
                    amount = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                    rate = table.Column<decimal>(type: "numeric(24,12)", precision: 24, scale: 12, nullable: false),
                    rate_source = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    rate_date = table.Column<DateOnly>(type: "date", nullable: true),
                    amount_in_base = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    method = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    notes = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    request_key = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_expenses", x => x.id);
                    table.CheckConstraint("ck_expenses_amount", "amount > 0 AND amount_in_base > 0 AND rate > 0");
                    table.CheckConstraint("ck_expenses_category", "category IN ('stay', 'transport', 'food', 'activities', 'shopping', 'fees', 'other')");
                    table.CheckConstraint("ck_expenses_currency", "currency ~ '^[A-Z]{3}$'");
                    table.ForeignKey(
                        name: "fk_expenses_trip_ledgers_trip_id",
                        column: x => x.trip_id,
                        principalSchema: "expenses",
                        principalTable: "trip_ledgers",
                        principalColumn: "trip_id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "settlements",
                schema: "expenses",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    trip_id = table.Column<Guid>(type: "uuid", nullable: false),
                    from_user = table.Column<Guid>(type: "uuid", nullable: false),
                    to_user = table.Column<Guid>(type: "uuid", nullable: false),
                    amount = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    paid_on = table.Column<DateOnly>(type: "date", nullable: false),
                    recorded_by = table.Column<Guid>(type: "uuid", nullable: false),
                    request_key = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_settlements", x => x.id);
                    table.CheckConstraint("ck_settlements", "amount > 0 AND from_user <> to_user");
                    table.ForeignKey(
                        name: "fk_settlements_trip_ledgers_trip_id",
                        column: x => x.trip_id,
                        principalSchema: "expenses",
                        principalTable: "trip_ledgers",
                        principalColumn: "trip_id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "expense_shares",
                schema: "expenses",
                columns: table => new
                {
                    expense_id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    weight = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    amount_in_base = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_expense_shares", x => new { x.expense_id, x.user_id });
                    table.CheckConstraint("ck_expense_shares", "weight > 0 AND amount_in_base >= 0");
                    table.ForeignKey(
                        name: "fk_expense_shares_expenses_expense_id",
                        column: x => x.expense_id,
                        principalSchema: "expenses",
                        principalTable: "expenses",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_expense_shares_user_id",
                schema: "expenses",
                table: "expense_shares",
                column: "user_id");

            migrationBuilder.CreateIndex(
                name: "ix_expenses_added_by",
                schema: "expenses",
                table: "expenses",
                column: "added_by");

            migrationBuilder.CreateIndex(
                name: "ix_expenses_paid_by",
                schema: "expenses",
                table: "expenses",
                column: "paid_by");

            migrationBuilder.CreateIndex(
                name: "ix_expenses_trip_id_spent_on",
                schema: "expenses",
                table: "expenses",
                columns: new[] { "trip_id", "spent_on" });

            migrationBuilder.CreateIndex(
                name: "ux_expenses_request_key",
                schema: "expenses",
                table: "expenses",
                columns: new[] { "trip_id", "added_by", "request_key" },
                unique: true,
                filter: "request_key IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_settlements_from_user",
                schema: "expenses",
                table: "settlements",
                column: "from_user");

            migrationBuilder.CreateIndex(
                name: "ix_settlements_to_user",
                schema: "expenses",
                table: "settlements",
                column: "to_user");

            migrationBuilder.CreateIndex(
                name: "ix_settlements_trip_id",
                schema: "expenses",
                table: "settlements",
                column: "trip_id");

            migrationBuilder.CreateIndex(
                name: "ux_settlements_request_key",
                schema: "expenses",
                table: "settlements",
                columns: new[] { "trip_id", "recorded_by", "request_key" },
                unique: true,
                filter: "request_key IS NOT NULL");

            // The shares of an expense always add up to exactly its amount. Checked at commit, when all rows are in.
            migrationBuilder.Sql("""
                CREATE FUNCTION expenses.check_shares() RETURNS trigger LANGUAGE plpgsql AS $$
                DECLARE
                    target uuid := CASE WHEN TG_TABLE_NAME = 'expenses' THEN (to_jsonb(NEW) ->> 'id')::uuid
                        WHEN TG_OP = 'DELETE' THEN (to_jsonb(OLD) ->> 'expense_id')::uuid
                        ELSE (to_jsonb(NEW) ->> 'expense_id')::uuid END;
                BEGIN
                    IF EXISTS (
                        SELECT 1 FROM expenses.expenses e
                        WHERE e.id = target AND e.amount_in_base <> COALESCE((SELECT sum(s.amount_in_base) FROM expenses.expense_shares s WHERE s.expense_id = e.id), 0)
                    ) THEN
                        RAISE EXCEPTION 'The shares of expense % do not add up to its amount', target USING ERRCODE = 'check_violation';
                    END IF;
                    RETURN NULL;
                END $$;

                CREATE CONSTRAINT TRIGGER expenses_shares_add_up AFTER INSERT OR UPDATE OF amount_in_base ON expenses.expenses
                    DEFERRABLE INITIALLY DEFERRED FOR EACH ROW EXECUTE FUNCTION expenses.check_shares();
                CREATE CONSTRAINT TRIGGER expense_shares_add_up AFTER INSERT OR UPDATE OR DELETE ON expenses.expense_shares
                    DEFERRABLE INITIALLY DEFERRED FOR EACH ROW EXECUTE FUNCTION expenses.check_shares();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS expenses.check_shares() CASCADE;");

            migrationBuilder.DropTable(
                name: "currency_rates",
                schema: "expenses");

            migrationBuilder.DropTable(
                name: "expense_shares",
                schema: "expenses");

            migrationBuilder.DropTable(
                name: "settlements",
                schema: "expenses");

            migrationBuilder.DropTable(
                name: "expenses",
                schema: "expenses");

            migrationBuilder.DropTable(
                name: "trip_ledgers",
                schema: "expenses");
        }
    }
}

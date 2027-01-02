using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PortfolioManager.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class OneActivePlanPerTicker : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Duplicates are never archived or deleted automatically: stop with an explanation and change nothing.
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [TradingDecisionPlans] WHERE [IsActive] = 1 GROUP BY [UserId], [Symbol] HAVING COUNT(*) > 1)
                    THROW 51000, 'A ticker has more than one active personal plan. Nothing was changed: archive the extra plan in Trading Decisions, then apply the migration again.', 1;
                """);

            migrationBuilder.DropIndex(
                name: "IX_TradingDecisionPlans_UserId_Symbol_Role_Intent_ManualAction",
                table: "TradingDecisionPlans");

            migrationBuilder.CreateIndex(
                name: "IX_TradingDecisionPlans_UserId_Symbol",
                table: "TradingDecisionPlans",
                columns: new[] { "UserId", "Symbol" },
                unique: true,
                filter: "[IsActive] = 1");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_TradingDecisionPlans_UserId_Symbol",
                table: "TradingDecisionPlans");

            migrationBuilder.CreateIndex(
                name: "IX_TradingDecisionPlans_UserId_Symbol_Role_Intent_ManualAction",
                table: "TradingDecisionPlans",
                columns: new[] { "UserId", "Symbol", "Role", "Intent", "ManualAction" },
                unique: true,
                filter: "[IsActive] = 1");
        }
    }
}

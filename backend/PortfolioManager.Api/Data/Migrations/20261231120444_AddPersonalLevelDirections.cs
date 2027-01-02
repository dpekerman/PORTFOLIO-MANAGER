using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PortfolioManager.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddPersonalLevelDirections : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "EntryDirection",
                table: "TradingDecisionPlans",
                type: "nvarchar(4)",
                maxLength: 4,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "StopDirection",
                table: "TradingDecisionPlans",
                type: "nvarchar(4)",
                maxLength: 4,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "TargetDirection",
                table: "TradingDecisionPlans",
                type: "nvarchar(4)",
                maxLength: 4,
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_TradingDecisionPlans_PersonalDirections",
                table: "TradingDecisionPlans",
                sql: "([EntryDirection] IS NULL OR [EntryDirection] IN ('Up','Down')) AND ([TargetDirection] IS NULL OR [TargetDirection] IN ('Up','Down')) AND ([StopDirection] IS NULL OR [StopDirection] IN ('Up','Down')) AND ([EntryPrice] IS NOT NULL OR [EntryDirection] IS NULL) AND ([TargetPrice] IS NOT NULL OR [TargetDirection] IS NULL) AND ([StopPrice] IS NOT NULL OR [StopDirection] IS NULL)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_TradingDecisionPlans_PersonalDirections",
                table: "TradingDecisionPlans");

            migrationBuilder.DropColumn(
                name: "EntryDirection",
                table: "TradingDecisionPlans");

            migrationBuilder.DropColumn(
                name: "StopDirection",
                table: "TradingDecisionPlans");

            migrationBuilder.DropColumn(
                name: "TargetDirection",
                table: "TradingDecisionPlans");
        }
    }
}

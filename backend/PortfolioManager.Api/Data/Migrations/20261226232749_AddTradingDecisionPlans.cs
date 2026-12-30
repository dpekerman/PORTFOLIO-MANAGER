using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PortfolioManager.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddTradingDecisionPlans : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "TradingDecisionPlans",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    UserId = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: false),
                    Symbol = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    CompanyName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    AnalysisSymbol = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: true),
                    AnalysisMarket = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: true),
                    AnalysisCurrency = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: true),
                    IdentityStatus = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    IdentityDetail = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    Role = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Intent = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    ManualAction = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: false),
                    EntryPrice = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: true),
                    TargetPrice = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: true),
                    StopPrice = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: true),
                    Currency = table.Column<string>(type: "nvarchar(3)", maxLength: 3, nullable: false),
                    Percentage = table.Column<decimal>(type: "decimal(9,4)", precision: 9, scale: 4, nullable: true),
                    Quantity = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: true),
                    NextCondition = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    Notes = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    IsIllustrative = table.Column<bool>(type: "bit", nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    ArchivedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    ArchiveReason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    RelationshipKey = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    RelatedPlanId = table.Column<long>(type: "bigint", nullable: true),
                    LastQuotePrice = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: true),
                    LastQuoteChangePct = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: true),
                    LastQuoteCurrency = table.Column<string>(type: "nvarchar(3)", maxLength: 3, nullable: true),
                    LastQuoteMarketState = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: true),
                    LastQuoteFetchedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    LastQuoteProviderAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TradingDecisionPlans", x => x.Id);
                    table.CheckConstraint("CK_TradingDecisionPlans_Prices", "([EntryPrice] IS NULL OR [EntryPrice] > 0) AND ([TargetPrice] IS NULL OR [TargetPrice] > 0) AND ([StopPrice] IS NULL OR [StopPrice] > 0)");
                    table.CheckConstraint("CK_TradingDecisionPlans_Sizing", "([Percentage] IS NULL OR ([Percentage] > 0 AND [Percentage] <= 100)) AND ([Quantity] IS NULL OR [Quantity] > 0)");
                    table.ForeignKey(
                        name: "FK_TradingDecisionPlans_TradingDecisionPlans_RelatedPlanId",
                        column: x => x.RelatedPlanId,
                        principalTable: "TradingDecisionPlans",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_TradingDecisionPlans_RelatedPlanId",
                table: "TradingDecisionPlans",
                column: "RelatedPlanId");

            migrationBuilder.CreateIndex(
                name: "IX_TradingDecisionPlans_UserId_IsActive_UpdatedAtUtc",
                table: "TradingDecisionPlans",
                columns: new[] { "UserId", "IsActive", "UpdatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_TradingDecisionPlans_UserId_RelationshipKey",
                table: "TradingDecisionPlans",
                columns: new[] { "UserId", "RelationshipKey" });

            migrationBuilder.CreateIndex(
                name: "IX_TradingDecisionPlans_UserId_Symbol_Role_Intent_ManualAction",
                table: "TradingDecisionPlans",
                columns: new[] { "UserId", "Symbol", "Role", "Intent", "ManualAction" },
                unique: true,
                filter: "[IsActive] = 1");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "TradingDecisionPlans");
        }
    }
}

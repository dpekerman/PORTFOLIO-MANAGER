using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PortfolioManager.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddTradingDecisionTechnicalSnapshots : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "TradingDecisionTechnicalSnapshots",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    UserId = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: false),
                    Symbol = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    AnalysisSymbol = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: true),
                    AnalysisMarket = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: true),
                    AnalysisCurrency = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: true),
                    EvidenceSession = table.Column<DateOnly>(type: "date", nullable: false),
                    ComputedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    Status = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    EvidenceVersion = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: false),
                    InputHash = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    SnapshotJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    ErrorSummary = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TradingDecisionTechnicalSnapshots", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_TradingDecisionTechnicalSnapshots_UserId_Symbol_EvidenceSession",
                table: "TradingDecisionTechnicalSnapshots",
                columns: new[] { "UserId", "Symbol", "EvidenceSession" },
                descending: new[] { false, false, true });

            migrationBuilder.CreateIndex(
                name: "IX_TradingDecisionTechnicalSnapshots_UserId_Symbol_EvidenceSession_InputHash",
                table: "TradingDecisionTechnicalSnapshots",
                columns: new[] { "UserId", "Symbol", "EvidenceSession", "InputHash" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "TradingDecisionTechnicalSnapshots");
        }
    }
}

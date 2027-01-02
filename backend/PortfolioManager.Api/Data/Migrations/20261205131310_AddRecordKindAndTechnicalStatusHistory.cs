using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PortfolioManager.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddRecordKindAndTechnicalStatusHistory : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateOnly>(
                name: "ConfirmedSessionDate",
                table: "SignalAuditEvents",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "RecordKind",
                table: "SignalAuditEvents",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "TechnicalStatusHistories",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    UserId = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: false),
                    Symbol = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    AnalysisSymbol = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    SessionDate = table.Column<DateOnly>(type: "date", nullable: false),
                    Status = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    Price = table.Column<decimal>(type: "decimal(18,6)", nullable: true),
                    Reason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    IndicatorsJson = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    CapturedAtUtc = table.Column<DateTime>(type: "datetime2(3)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TechnicalStatusHistories", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_SignalAuditEvents_UserId_RecordKind_Status",
                table: "SignalAuditEvents",
                columns: new[] { "UserId", "RecordKind", "Status" });

            migrationBuilder.CreateIndex(
                name: "UX_TechnicalStatusHistory_UserSymbolSession",
                table: "TechnicalStatusHistories",
                columns: new[] { "UserId", "Symbol", "SessionDate" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "TechnicalStatusHistories");

            migrationBuilder.DropIndex(
                name: "IX_SignalAuditEvents_UserId_RecordKind_Status",
                table: "SignalAuditEvents");

            migrationBuilder.DropColumn(
                name: "ConfirmedSessionDate",
                table: "SignalAuditEvents");

            migrationBuilder.DropColumn(
                name: "RecordKind",
                table: "SignalAuditEvents");
        }
    }
}

using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PortfolioManager.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddSwingPriceAlerts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "SwingAlertCheckRuns",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    StartedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    TradingDate = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                    Status = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    PositionsMonitored = table.Column<int>(type: "int", nullable: false),
                    UsableQuotes = table.Column<int>(type: "int", nullable: false),
                    AlertsRaised = table.Column<int>(type: "int", nullable: false),
                    DeliveryFailures = table.Column<int>(type: "int", nullable: false),
                    Detail = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SwingAlertCheckRuns", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "SwingPriceAlerts",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    OwnerUserId = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: false),
                    Account = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: false),
                    Symbol = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    TradeEpisodeId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Kind = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                    LevelSource = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                    LevelPrice = table.Column<decimal>(type: "decimal(18,4)", nullable: false),
                    Currency = table.Column<string>(type: "nvarchar(3)", maxLength: 3, nullable: false),
                    BreachSequence = table.Column<int>(type: "int", nullable: false),
                    IdempotencyKey = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: false),
                    TriggerObservedPrice = table.Column<decimal>(type: "decimal(18,4)", nullable: false),
                    QuoteTimestampUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    SessionDate = table.Column<DateTime>(type: "date", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    DeliveryState = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    AttemptCount = table.Column<int>(type: "int", nullable: false),
                    LastAttemptUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    SentAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    LastError = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    Status = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                    ResolvedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    ResolutionReason = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: true),
                    RecoveryVerifiedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    EodReminderSession = table.Column<DateTime>(type: "date", nullable: true),
                    EodReminderState = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: true),
                    EodReminderAttempts = table.Column<int>(type: "int", nullable: false),
                    EodReminderSentAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SwingPriceAlerts", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "SwingQuoteObservations",
                columns: table => new
                {
                    Symbol = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    LastProviderTimestampUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    LastAdvancedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    LastObservedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    Samples = table.Column<int>(type: "int", nullable: false),
                    AgeSumSeconds = table.Column<long>(type: "bigint", nullable: false),
                    MaxAgeSeconds = table.Column<int>(type: "int", nullable: false),
                    LastAgeSeconds = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SwingQuoteObservations", x => x.Symbol);
                });

            migrationBuilder.CreateIndex(
                name: "IX_SwingAlertCheckRuns_TradingDate_StartedAtUtc",
                table: "SwingAlertCheckRuns",
                columns: new[] { "TradingDate", "StartedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_SwingPriceAlerts_IdempotencyKey",
                table: "SwingPriceAlerts",
                column: "IdempotencyKey",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SwingPriceAlerts_OwnerUserId_Status",
                table: "SwingPriceAlerts",
                columns: new[] { "OwnerUserId", "Status" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "SwingAlertCheckRuns");

            migrationBuilder.DropTable(
                name: "SwingPriceAlerts");

            migrationBuilder.DropTable(
                name: "SwingQuoteObservations");
        }
    }
}

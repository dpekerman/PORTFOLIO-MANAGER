using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PortfolioManager.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddTradingDecisionMonitoring : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "TradingDecisionMonitorEvents",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    EventKey = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    IdempotencyKey = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    UserId = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: false),
                    Symbol = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    CompanyName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Exchange = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Currency = table.Column<string>(type: "nvarchar(3)", maxLength: 3, nullable: false),
                    SourceType = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    LevelKey = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: false),
                    LevelKind = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    Classification = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    Label = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: false),
                    LowerPrice = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    UpperPrice = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    AnchorPrice = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    PriceBasis = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    Atr = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: true),
                    TriggerDirection = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                    EvidenceSession = table.Column<DateOnly>(type: "date", nullable: false),
                    PolicyVersion = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: false),
                    EpisodeKey = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: false),
                    EpisodeSequence = table.Column<int>(type: "int", nullable: false),
                    PreviousState = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    CurrentState = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    EventType = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    Severity = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    ObservedPrice = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    QuoteTimestampUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    QuoteFetchedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    ObservedReason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    ReasonsJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    ApplicationFinalAction = table.Column<string>(type: "nvarchar(160)", maxLength: 160, nullable: true),
                    ApplicationFinalActionId = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: true),
                    ManualPlanId = table.Column<long>(type: "bigint", nullable: true),
                    ManualIntent = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: true),
                    ManualAction = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: true),
                    ManualNextCondition = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    ManualNotes = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    IsIllustrative = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TradingDecisionMonitorEvents", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "TradingDecisionMonitorRuns",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    UserId = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: false),
                    StartedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CompletedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    TradingDate = table.Column<DateOnly>(type: "date", nullable: false),
                    Status = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    SymbolsRequested = table.Column<int>(type: "int", nullable: false),
                    UsableQuotes = table.Column<int>(type: "int", nullable: false),
                    StatesEvaluated = table.Column<int>(type: "int", nullable: false),
                    TransitionsCreated = table.Column<int>(type: "int", nullable: false),
                    EventsCreated = table.Column<int>(type: "int", nullable: false),
                    DeliveriesCreated = table.Column<int>(type: "int", nullable: false),
                    SuppressedAmbiguousDirections = table.Column<int>(type: "int", nullable: false),
                    Detail = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TradingDecisionMonitorRuns", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "TradingDecisionMonitorStates",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    MonitorKey = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    UserId = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: false),
                    Symbol = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    CompanyName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Exchange = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Currency = table.Column<string>(type: "nvarchar(3)", maxLength: 3, nullable: false),
                    SourceType = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    LevelKey = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: false),
                    LevelKind = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    Classification = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    Label = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: false),
                    LowerPrice = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    UpperPrice = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    AnchorPrice = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    PriceBasis = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    Atr = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: true),
                    TriggerDirection = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                    EvidenceSession = table.Column<DateOnly>(type: "date", nullable: false),
                    PolicyVersion = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: false),
                    EpisodeKey = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: false),
                    EpisodeSequence = table.Column<int>(type: "int", nullable: false),
                    PreviousState = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    CurrentState = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    StateEnteredAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    FirstTouchedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    FirstCrossedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    LastObservedPrice = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: true),
                    LastQuoteTimestampUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    LastProcessedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    LastEventKey = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                    ApplicationFinalAction = table.Column<string>(type: "nvarchar(160)", maxLength: 160, nullable: true),
                    ApplicationFinalActionId = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: true),
                    ManualPlanId = table.Column<long>(type: "bigint", nullable: true),
                    ManualIntent = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: true),
                    ManualAction = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: true),
                    ManualNextCondition = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    ManualNotes = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    IsIllustrative = table.Column<bool>(type: "bit", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TradingDecisionMonitorStates", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "TradingDecisionNotificationDeliveries",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    EventId = table.Column<long>(type: "bigint", nullable: false),
                    DeliveryKey = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    Mode = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                    EventType = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    Severity = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Status = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Subject = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    PreviewHtml = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    BodyHash = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    AttemptCount = table.Column<int>(type: "int", nullable: false),
                    LastAttemptAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    NextAttemptAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    LeaseUntilUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    SentAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    ProviderMessageId = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    CoveredBySwingAlert = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    LastError = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TradingDecisionNotificationDeliveries", x => x.Id);
                    table.ForeignKey(
                        name: "FK_TradingDecisionNotificationDeliveries_TradingDecisionMonitorEvents_EventId",
                        column: x => x.EventId,
                        principalTable: "TradingDecisionMonitorEvents",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_TradingDecisionMonitorEvents_EventKey",
                table: "TradingDecisionMonitorEvents",
                column: "EventKey",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_TradingDecisionMonitorEvents_IdempotencyKey",
                table: "TradingDecisionMonitorEvents",
                column: "IdempotencyKey",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_TradingDecisionMonitorEvents_UserId_EpisodeKey",
                table: "TradingDecisionMonitorEvents",
                columns: new[] { "UserId", "EpisodeKey" });

            migrationBuilder.CreateIndex(
                name: "IX_TradingDecisionMonitorEvents_UserId_Symbol_CreatedAtUtc",
                table: "TradingDecisionMonitorEvents",
                columns: new[] { "UserId", "Symbol", "CreatedAtUtc" },
                descending: new[] { false, false, true });

            migrationBuilder.CreateIndex(
                name: "IX_TradingDecisionMonitorRuns_UserId_TradingDate_StartedAtUtc",
                table: "TradingDecisionMonitorRuns",
                columns: new[] { "UserId", "TradingDate", "StartedAtUtc" },
                descending: new[] { false, false, true });

            migrationBuilder.CreateIndex(
                name: "IX_TradingDecisionMonitorStates_MonitorKey",
                table: "TradingDecisionMonitorStates",
                column: "MonitorKey",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_TradingDecisionMonitorStates_UserId_EpisodeKey",
                table: "TradingDecisionMonitorStates",
                columns: new[] { "UserId", "EpisodeKey" });

            migrationBuilder.CreateIndex(
                name: "IX_TradingDecisionMonitorStates_UserId_Symbol_CurrentState",
                table: "TradingDecisionMonitorStates",
                columns: new[] { "UserId", "Symbol", "CurrentState" });

            migrationBuilder.CreateIndex(
                name: "IX_TradingDecisionNotificationDeliveries_DeliveryKey",
                table: "TradingDecisionNotificationDeliveries",
                column: "DeliveryKey",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_TradingDecisionNotificationDeliveries_EventId",
                table: "TradingDecisionNotificationDeliveries",
                column: "EventId");

            migrationBuilder.CreateIndex(
                name: "IX_TradingDecisionNotificationDeliveries_Status_NextAttemptAtUtc",
                table: "TradingDecisionNotificationDeliveries",
                columns: new[] { "Status", "NextAttemptAtUtc" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "TradingDecisionMonitorRuns");

            migrationBuilder.DropTable(
                name: "TradingDecisionMonitorStates");

            migrationBuilder.DropTable(
                name: "TradingDecisionNotificationDeliveries");

            migrationBuilder.DropTable(
                name: "TradingDecisionMonitorEvents");
        }
    }
}

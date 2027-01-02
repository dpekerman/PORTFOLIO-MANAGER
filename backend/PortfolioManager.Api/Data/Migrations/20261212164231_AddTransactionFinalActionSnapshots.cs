using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PortfolioManager.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddTransactionFinalActionSnapshots : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "TransactionFinalActionSnapshots",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    TransactionId = table.Column<int>(type: "int", nullable: false),
                    UserId = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: true),
                    Symbol = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    AccountType = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    RoleAtTrade = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: true),
                    ExecutionDate = table.Column<DateOnly>(type: "date", nullable: false),
                    ExecutionTimeKnown = table.Column<bool>(type: "bit", nullable: false),
                    RecordedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CaptureMethod = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    RuleVersion = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Status = table.Column<string>(type: "nvarchar(12)", maxLength: 12, nullable: false),
                    UnavailableReason = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: true),
                    FinalActionId = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: true),
                    FinalActionLabel = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: true),
                    EvaluatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    EvaluationSession = table.Column<DateOnly>(type: "date", nullable: true),
                    SourceEventId = table.Column<long>(type: "bigint", nullable: true),
                    SourceOrigin = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TransactionFinalActionSnapshots", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "UX_TransactionFinalActionSnapshots_TransactionId",
                table: "TransactionFinalActionSnapshots",
                column: "TransactionId",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "TransactionFinalActionSnapshots");
        }
    }
}

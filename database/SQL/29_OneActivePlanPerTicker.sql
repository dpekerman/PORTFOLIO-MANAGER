-- One active personal Trading Decision plan per user and ticker.
-- EF equivalent: 20270102021323_OneActivePlanPerTicker (generated with `dotnet ef migrations script --idempotent`).
-- Needs the owner's approval. Take a backup first and stop the API. Safe to run again.
-- Preferred: cd backend\PortfolioManager.Api ; dotnet ef database update
-- It refuses, and changes nothing, while any ticker has two active plans.
SET XACT_ABORT ON;
SET QUOTED_IDENTIFIER ON;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20270102021323_OneActivePlanPerTicker'
)
BEGIN
    IF EXISTS (SELECT 1 FROM [TradingDecisionPlans] WHERE [IsActive] = 1 GROUP BY [UserId], [Symbol] HAVING COUNT(*) > 1)
        THROW 51000, 'A ticker has more than one active personal plan. Nothing was changed: archive the extra plan in Trading Decisions, then apply the migration again.', 1;

    DROP INDEX [IX_TradingDecisionPlans_UserId_Symbol_Role_Intent_ManualAction] ON [TradingDecisionPlans];

    EXEC(N'CREATE UNIQUE INDEX [IX_TradingDecisionPlans_UserId_Symbol] ON [TradingDecisionPlans] ([UserId], [Symbol]) WHERE [IsActive] = 1');

    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20270102021323_OneActivePlanPerTicker', N'10.0.15');
END;
COMMIT;
GO

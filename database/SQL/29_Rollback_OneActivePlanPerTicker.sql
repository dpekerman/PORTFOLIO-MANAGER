-- Rollback of 29_OneActivePlanPerTicker.sql: restores the previous index. No rows are changed. Safe to run again.
SET XACT_ABORT ON;
SET QUOTED_IDENTIFIER ON;
GO

BEGIN TRANSACTION;
IF EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20270102021323_OneActivePlanPerTicker'
)
BEGIN
    DROP INDEX [IX_TradingDecisionPlans_UserId_Symbol] ON [TradingDecisionPlans];

    EXEC(N'CREATE UNIQUE INDEX [IX_TradingDecisionPlans_UserId_Symbol_Role_Intent_ManualAction] ON [TradingDecisionPlans] ([UserId], [Symbol], [Role], [Intent], [ManualAction]) WHERE [IsActive] = 1');

    DELETE FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20270102021323_OneActivePlanPerTicker';
END;
COMMIT;
GO

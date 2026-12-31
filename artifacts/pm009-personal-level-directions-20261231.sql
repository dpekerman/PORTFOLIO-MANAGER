BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261231120444_AddPersonalLevelDirections'
)
BEGIN
    ALTER TABLE [TradingDecisionPlans] ADD [EntryDirection] nvarchar(4) NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261231120444_AddPersonalLevelDirections'
)
BEGIN
    ALTER TABLE [TradingDecisionPlans] ADD [StopDirection] nvarchar(4) NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261231120444_AddPersonalLevelDirections'
)
BEGIN
    ALTER TABLE [TradingDecisionPlans] ADD [TargetDirection] nvarchar(4) NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261231120444_AddPersonalLevelDirections'
)
BEGIN
    EXEC(N'ALTER TABLE [TradingDecisionPlans] ADD CONSTRAINT [CK_TradingDecisionPlans_PersonalDirections] CHECK (([EntryDirection] IS NULL OR [EntryDirection] IN (''Up'',''Down'')) AND ([TargetDirection] IS NULL OR [TargetDirection] IN (''Up'',''Down'')) AND ([StopDirection] IS NULL OR [StopDirection] IN (''Up'',''Down'')) AND ([EntryPrice] IS NOT NULL OR [EntryDirection] IS NULL) AND ([TargetPrice] IS NOT NULL OR [TargetDirection] IS NULL) AND ([StopPrice] IS NOT NULL OR [StopDirection] IS NULL))');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261231120444_AddPersonalLevelDirections'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261231120444_AddPersonalLevelDirections', N'10.0.15');
END;

COMMIT;
GO

-- PM-028: RecordKind + ConfirmedSessionDate on SignalAuditEvents, and the TechnicalStatusHistory table.
-- Mirrors EF migration 20261205131310_AddRecordKindAndTechnicalStatusHistory.
-- Additive and idempotent: no existing row is updated, so legacy signals keep RecordKind NULL (Legacy / unclassified).
-- Run against the explicitly selected application database; no USE override.
SET XACT_ABORT ON;

IF COL_LENGTH(N'dbo.SignalAuditEvents', N'RecordKind') IS NULL
    ALTER TABLE [dbo].[SignalAuditEvents] ADD [RecordKind] NVARCHAR(20) NULL;
IF COL_LENGTH(N'dbo.SignalAuditEvents', N'ConfirmedSessionDate') IS NULL
    ALTER TABLE [dbo].[SignalAuditEvents] ADD [ConfirmedSessionDate] DATE NULL;

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_SignalAuditEvents_UserId_RecordKind_Status' AND object_id = OBJECT_ID(N'dbo.SignalAuditEvents'))
    EXEC(N'CREATE INDEX [IX_SignalAuditEvents_UserId_RecordKind_Status] ON [dbo].[SignalAuditEvents] ([UserId], [RecordKind], [Status]);');

IF OBJECT_ID(N'dbo.TechnicalStatusHistories', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[TechnicalStatusHistories] (
        [Id]             BIGINT IDENTITY(1,1) NOT NULL,
        [UserId]         NVARCHAR(450)  NOT NULL,
        [Symbol]         NVARCHAR(30)   NOT NULL,
        [AnalysisSymbol] NVARCHAR(30)   NOT NULL,
        [SessionDate]    DATE           NOT NULL,
        [Status]         NVARCHAR(30)   NOT NULL,
        [Price]          DECIMAL(18,6)  NULL,
        [Reason]         NVARCHAR(500)  NULL,
        [IndicatorsJson] NVARCHAR(MAX)  NULL,
        [CapturedAtUtc]  DATETIME2(3)   NOT NULL,
        CONSTRAINT [PK_TechnicalStatusHistories] PRIMARY KEY ([Id])
    );
END;

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_TechnicalStatusHistory_UserSymbolSession' AND object_id = OBJECT_ID(N'dbo.TechnicalStatusHistories'))
    EXEC(N'CREATE UNIQUE INDEX [UX_TechnicalStatusHistory_UserSymbolSession] ON [dbo].[TechnicalStatusHistories] ([UserId], [Symbol], [SessionDate]);');

IF OBJECT_ID(N'dbo.__EFMigrationsHistory', N'U') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM [dbo].[__EFMigrationsHistory] WHERE [MigrationId] = N'20261205131310_AddRecordKindAndTechnicalStatusHistory')
    INSERT INTO [dbo].[__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261205131310_AddRecordKindAndTechnicalStatusHistory', N'8.0.10');

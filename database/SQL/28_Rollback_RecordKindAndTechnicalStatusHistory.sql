-- PM-028 ROLLBACK (the APPROVED data-preserving method). REVIEW ONLY: run solely against an explicitly authorized database,
-- after a full backup. Never run it "just to try".
--
-- EF `Down` vs this script:
--   * EF `Down` (dotnet ef database update <previous migration>) drops RecordKind / ConfirmedSessionDate / TechnicalStatusHistories
--     with NO preservation. Use it only before any #28 data has been written (all new columns are NULL, the history table is empty).
--   * This script first archives everything #28 added, then reverts the schema, in ONE transaction. It is the method to use once
--     the application has captured Technical Events, technical history, or new recommendations carrying a RecordKind.
--
-- What is preserved (archive tables, created only if they do not already exist - an existing archive aborts the script):
--   Archive_PM028_SignalKinds           Id, UserId, EpisodeKey, RecordKind, ConfirmedSessionDate of EVERY row that has either value
--                                       (recommendations created after #28 included, so none silently becomes Legacy).
--   Archive_PM028_TechnicalEvents       the complete Technical Event rows (identity, prices, dates, context, supersession links).
--   Archive_PM028_TechnicalStatusHistories  the complete technical history.
-- Legacy rows, user actions and transaction links are never modified. Technical Event rows are removed from the live table only
-- after they are archived (the pre-#28 application does not know the TE: signal types).
-- To bring everything back: re-apply 28_AddRecordKindAndTechnicalStatusHistory.sql, then run 28_Restore_RecordKindAndTechnicalStatusHistory.sql.
SET XACT_ABORT ON;
BEGIN TRY
    BEGIN TRANSACTION;

    IF OBJECT_ID(N'dbo.__EFMigrationsHistory', N'U') IS NULL
        THROW 51028, 'PM-028 rollback refused: unknown migration history.', 1;
    IF EXISTS (SELECT 1 FROM dbo.__EFMigrationsHistory WHERE MigrationId > N'20261205131310_AddRecordKindAndTechnicalStatusHistory')
        THROW 51028, 'PM-028 rollback refused: later migrations exist.', 1;
    IF OBJECT_ID(N'dbo.Archive_PM028_SignalKinds', N'U') IS NOT NULL
       OR OBJECT_ID(N'dbo.Archive_PM028_TechnicalEvents', N'U') IS NOT NULL
       OR OBJECT_ID(N'dbo.Archive_PM028_TechnicalStatusHistories', N'U') IS NOT NULL
        THROW 51028, 'PM-028 rollback refused: an archive already exists. Restore or rename it first; archives are never overwritten.', 1;

    IF COL_LENGTH(N'dbo.SignalAuditEvents', N'RecordKind') IS NOT NULL
    BEGIN
        EXEC(N'SELECT Id, UserId, EpisodeKey, RecordKind, ConfirmedSessionDate
               INTO dbo.Archive_PM028_SignalKinds FROM dbo.SignalAuditEvents
               WHERE RecordKind IS NOT NULL OR ConfirmedSessionDate IS NOT NULL;');
        EXEC(N'SELECT * INTO dbo.Archive_PM028_TechnicalEvents FROM dbo.SignalAuditEvents WHERE RecordKind = N''TechnicalEvent'';');
    END;

    IF OBJECT_ID(N'dbo.TechnicalStatusHistories', N'U') IS NOT NULL
    BEGIN
        EXEC(N'SELECT * INTO dbo.Archive_PM028_TechnicalStatusHistories FROM dbo.TechnicalStatusHistories;');
        DROP TABLE dbo.TechnicalStatusHistories;
    END;

    IF COL_LENGTH(N'dbo.SignalAuditEvents', N'RecordKind') IS NOT NULL
    BEGIN
        EXEC(N'DELETE FROM dbo.SignalAuditEvents WHERE RecordKind = N''TechnicalEvent'';
               DROP INDEX IF EXISTS [IX_SignalAuditEvents_UserId_RecordKind_Status] ON dbo.SignalAuditEvents;
               ALTER TABLE dbo.SignalAuditEvents DROP COLUMN RecordKind;');
    END;
    IF COL_LENGTH(N'dbo.SignalAuditEvents', N'ConfirmedSessionDate') IS NOT NULL
        ALTER TABLE dbo.SignalAuditEvents DROP COLUMN ConfirmedSessionDate;

    DELETE FROM dbo.__EFMigrationsHistory WHERE MigrationId = N'20261205131310_AddRecordKindAndTechnicalStatusHistory';
    COMMIT TRANSACTION;
END TRY
BEGIN CATCH
    IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
    THROW;
END CATCH;

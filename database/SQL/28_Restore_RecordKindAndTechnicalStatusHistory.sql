-- PM-028 RESTORE: re-attaches what 28_Rollback_RecordKindAndTechnicalStatusHistory.sql archived.
-- Procedure: (1) re-apply 28_AddRecordKindAndTechnicalStatusHistory.sql, (2) run this script. REVIEW ONLY; back up first.
-- Safe and repeatable: it matches rows by identity (Id + UserId + EpisodeKey), never creates a duplicate, and on success renames
-- the archives (suffix _Restored_<timestamp>) so a later rollback can create fresh ones. With no archive it does nothing.
SET XACT_ABORT ON;
BEGIN TRY
    BEGIN TRANSACTION;

    IF COL_LENGTH(N'dbo.SignalAuditEvents', N'RecordKind') IS NULL OR OBJECT_ID(N'dbo.TechnicalStatusHistories', N'U') IS NULL
        THROW 51029, 'PM-028 restore refused: re-apply 28_AddRecordKindAndTechnicalStatusHistory.sql first.', 1;

    IF OBJECT_ID(N'dbo.Archive_PM028_SignalKinds', N'U') IS NULL
    BEGIN
        PRINT 'PM-028 restore: no archive found; nothing to do.';
        COMMIT TRANSACTION;
        RETURN;
    END;

    -- Identity safety: an archived Technical Event Id must not already belong to a different record.
    IF OBJECT_ID(N'dbo.Archive_PM028_TechnicalEvents', N'U') IS NOT NULL
       AND EXISTS (SELECT 1 FROM dbo.Archive_PM028_TechnicalEvents a JOIN dbo.SignalAuditEvents e ON e.Id = a.Id
                   WHERE e.UserId <> a.UserId OR e.EpisodeKey <> a.EpisodeKey)
        THROW 51029, 'PM-028 restore refused: an archived Technical Event Id is now used by a different record.', 1;

    -- 1. Classification metadata of every archived row that still exists (recommendations stay Recommendation, never Legacy).
    EXEC(N'UPDATE e SET e.RecordKind = k.RecordKind, e.ConfirmedSessionDate = k.ConfirmedSessionDate
           FROM dbo.SignalAuditEvents e
           JOIN dbo.Archive_PM028_SignalKinds k ON k.Id = e.Id AND k.UserId = e.UserId AND k.EpisodeKey = e.EpisodeKey
           WHERE e.RecordKind IS NULL AND k.RecordKind IS NOT NULL;
           UPDATE e SET e.ConfirmedSessionDate = k.ConfirmedSessionDate
           FROM dbo.SignalAuditEvents e
           JOIN dbo.Archive_PM028_SignalKinds k ON k.Id = e.Id AND k.UserId = e.UserId AND k.EpisodeKey = e.EpisodeKey
           WHERE e.ConfirmedSessionDate IS NULL AND k.ConfirmedSessionDate IS NOT NULL;');

    -- 2. Technical Events, with their original identity and supersession links.
    IF OBJECT_ID(N'dbo.Archive_PM028_TechnicalEvents', N'U') IS NOT NULL
        EXEC(N'SET IDENTITY_INSERT dbo.SignalAuditEvents ON;
               INSERT INTO dbo.SignalAuditEvents (Id, UserId, Symbol, AnalysisSymbol, Currency, SignalType, SignalCategory, Direction, SignalDate,
                   CapturedAtUtc, SignalPrice, Score, Role, Source, Origin, RuleVersion, EpisodeKey, EpisodeEndedDate, ContextJson, MyAction,
                   MyActionNote, MyActionUpdatedUtc, LinkedTransactionId, EligibilityStatus, BasisClose, Status, StatusChangedAtUtc, StatusReason,
                   SupersededByEventId, LastValidatedAtUtc, PerformanceAudited, RecordKind, ConfirmedSessionDate)
               SELECT a.Id, a.UserId, a.Symbol, a.AnalysisSymbol, a.Currency, a.SignalType, a.SignalCategory, a.Direction, a.SignalDate,
                   a.CapturedAtUtc, a.SignalPrice, a.Score, a.Role, a.Source, a.Origin, a.RuleVersion, a.EpisodeKey, a.EpisodeEndedDate, a.ContextJson, a.MyAction,
                   a.MyActionNote, a.MyActionUpdatedUtc, a.LinkedTransactionId, a.EligibilityStatus, a.BasisClose, a.Status, a.StatusChangedAtUtc, a.StatusReason,
                   a.SupersededByEventId, a.LastValidatedAtUtc, a.PerformanceAudited, a.RecordKind, a.ConfirmedSessionDate
               FROM dbo.Archive_PM028_TechnicalEvents a
               WHERE NOT EXISTS (SELECT 1 FROM dbo.SignalAuditEvents e WHERE e.UserId = a.UserId AND e.EpisodeKey = a.EpisodeKey)
                 AND NOT EXISTS (SELECT 1 FROM dbo.SignalAuditEvents e WHERE e.Id = a.Id);
               SET IDENTITY_INSERT dbo.SignalAuditEvents OFF;');

    -- 3. Technical history, original identity.
    IF OBJECT_ID(N'dbo.Archive_PM028_TechnicalStatusHistories', N'U') IS NOT NULL
        EXEC(N'SET IDENTITY_INSERT dbo.TechnicalStatusHistories ON;
               INSERT INTO dbo.TechnicalStatusHistories (Id, UserId, Symbol, AnalysisSymbol, SessionDate, Status, Price, Reason, IndicatorsJson, CapturedAtUtc)
               SELECT a.Id, a.UserId, a.Symbol, a.AnalysisSymbol, a.SessionDate, a.Status, a.Price, a.Reason, a.IndicatorsJson, a.CapturedAtUtc
               FROM dbo.Archive_PM028_TechnicalStatusHistories a
               WHERE NOT EXISTS (SELECT 1 FROM dbo.TechnicalStatusHistories h WHERE h.UserId = a.UserId AND h.Symbol = a.Symbol AND h.SessionDate = a.SessionDate)
                 AND NOT EXISTS (SELECT 1 FROM dbo.TechnicalStatusHistories h WHERE h.Id = a.Id);
               SET IDENTITY_INSERT dbo.TechnicalStatusHistories OFF;');

    -- 4. Retire the archives (kept, renamed) so the restore cannot run twice and a later rollback can archive afresh.
    DECLARE @sfx NVARCHAR(40) = N'_Restored_' + FORMAT(SYSUTCDATETIME(), 'yyyyMMddHHmmss');
    DECLARE @sql NVARCHAR(400);
    IF OBJECT_ID(N'dbo.Archive_PM028_SignalKinds', N'U') IS NOT NULL
    BEGIN SET @sql = N'EXEC sp_rename N''dbo.Archive_PM028_SignalKinds'', N''Archive_PM028_SignalKinds' + @sfx + N''';'; EXEC(@sql); END;
    IF OBJECT_ID(N'dbo.Archive_PM028_TechnicalEvents', N'U') IS NOT NULL
    BEGIN SET @sql = N'EXEC sp_rename N''dbo.Archive_PM028_TechnicalEvents'', N''Archive_PM028_TechnicalEvents' + @sfx + N''';'; EXEC(@sql); END;
    IF OBJECT_ID(N'dbo.Archive_PM028_TechnicalStatusHistories', N'U') IS NOT NULL
    BEGIN SET @sql = N'EXEC sp_rename N''dbo.Archive_PM028_TechnicalStatusHistories'', N''Archive_PM028_TechnicalStatusHistories' + @sfx + N''';'; EXEC(@sql); END;

    COMMIT TRANSACTION;
END TRY
BEGIN CATCH
    IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
    THROW;
END CATCH;

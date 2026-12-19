-- PM-028 ACCEPTANCE DATA. Seeds deterministic Signal Tracker rows into an ISOLATED copy of the application database.
-- Refuses to run unless the server is a LocalDB instance and the database name starts with PM028 (never the live database).
-- Prerequisite: the #28 schema is already applied (28_AddRecordKindAndTechnicalStatusHistory.sql or the EF migration).
-- Idempotent: it first removes every Signal Tracker row/history row of the acceptance copy, then inserts the dataset again.
SET XACT_ABORT ON;
IF @@SERVERNAME NOT LIKE N'%LOCALDB#%' OR DB_NAME() NOT LIKE N'PM028%'
    THROW 51099, 'Acceptance seed refused: it only runs on a LocalDB database named PM028*.', 1;

DECLARE @u NVARCHAR(450) = (SELECT TOP 1 u.Id FROM AspNetUsers u JOIN AspNetUserRoles ur ON ur.UserId = u.Id JOIN AspNetRoles r ON r.Id = ur.RoleId
                            WHERE r.Name = N'Admin' ORDER BY u.Email);
IF @u IS NULL THROW 51098, 'Acceptance seed: no Admin user found in this database.', 1;
DECLARE @tx INT = (SELECT TOP 1 Id FROM PortfolioItems ORDER BY Id);
DECLARE @now DATETIME2(3) = SYSUTCDATETIME();
DECLARE @stale DATETIME2(3) = DATEADD(DAY, -10, SYSUTCDATETIME());
DECLARE @today DATE = CAST(GETDATE() AS DATE);

BEGIN TRANSACTION;
UPDATE dbo.SignalAuditEvents SET SupersededByEventId = NULL;
DELETE FROM dbo.SignalAuditEvents;
DELETE FROM dbo.TechnicalStatusHistories;

-- Technical Events
INSERT INTO dbo.SignalAuditEvents (UserId,Symbol,AnalysisSymbol,Currency,SignalType,SignalCategory,Direction,SignalDate,CapturedAtUtc,SignalPrice,Role,Source,Origin,RuleVersion,EpisodeKey,EpisodeEndedDate,ContextJson,MyAction,EligibilityStatus,Status,StatusChangedAtUtc,StatusReason,LastValidatedAtUtc,PerformanceAudited,RecordKind,ConfirmedSessionDate)
VALUES
(@u,N'ACCB.TO',N'ACCB.TO',N'CAD',N'TE:BULLISH_CONFIRMATION',N'Advisory',N'Buy',DATEADD(DAY,-3,@today),DATEADD(DAY,-3,@now),21.40,NULL,N'TechnicalAnalysis',N'Live',N'TECH-STATUS-1',N'TE:BULLISH_CONFIRMATION|ACCB.TO|T1',NULL,
 N'{"observedSession":"accept","status":"BullishConfirmation","previousStatus":"NeutralConsolidating","reason":"Confirmed breakout confirmed with no active breakdown.","indicators":["RSI 58.2","Trend: Constructive","Structure: BREAKOUT_CONFIRMED"],"conflicts":[]}',
 N'N/A',N'Verified',N'Active',NULL,NULL,@now,1,N'TechnicalEvent',DATEADD(DAY,-3,@today)),
(@u,N'ELVA.TO',N'ELVA.TO',N'CAD',N'TE:BEARISH_TREND_DAMAGE',N'Advisory',N'Sell',DATEADD(DAY,-2,@today),DATEADD(DAY,-2,@now),5.89,NULL,N'TechnicalAnalysis',N'Live',N'TECH-STATUS-1',N'TE:BEARISH_TREND_DAMAGE|ELVA.TO|T2',NULL,
 N'{"observedSession":"accept","status":"BearishTrendDamage","previousStatus":"NeutralConsolidating","reason":"Bearish moving-average stack (200 > 50 > Price): price is below both long-term averages.","indicators":["RSI 45.7","Trend: Waterfall / Falling Knife","Fib zone: Deep Pullback"],"conflicts":["Breakout pattern detected, but no close above its verified trigger."]}',
 N'N/A',N'Verified',N'Active',NULL,NULL,@now,1,N'TechnicalEvent',DATEADD(DAY,-2,@today)),
(@u,N'ACCI.TO',N'ACCI.TO',N'CAD',N'TE:BULLISH_CONFIRMATION',N'Advisory',N'Buy',DATEADD(DAY,-9,@today),DATEADD(DAY,-9,@now),15.10,NULL,N'TechnicalAnalysis',N'Live',N'TECH-STATUS-1',N'TE:BULLISH_CONFIRMATION|ACCI.TO|T3',DATEADD(DAY,-5,@today),
 N'{"status":"BullishConfirmation","previousStatus":"NeutralConsolidating","reason":"Confirmed support reclaim.","indicators":["RSI 55.0"],"conflicts":[]}',
 N'N/A',N'Verified',N'Invalidated',DATEADD(DAY,-5,@now),N'Technical condition ended: now Neutral / Consolidating',DATEADD(DAY,-5,@now),1,N'TechnicalEvent',DATEADD(DAY,-9,@today)),
(@u,N'ACCR.TO',N'ACCR.TO',N'CAD',N'TE:BULLISH_CONFIRMATION',N'Advisory',N'Buy',DATEADD(DAY,-12,@today),DATEADD(DAY,-12,@now),9.80,NULL,N'TechnicalAnalysis',N'Live',N'TECH-STATUS-1',N'TE:BULLISH_CONFIRMATION|ACCR.TO|T4',NULL,
 N'{"status":"BullishConfirmation","previousStatus":"NeutralConsolidating","reason":"Confirmed breakout.","indicators":["RSI 61.0"],"conflicts":[]}',
 N'N/A',N'Verified',N'Active',NULL,NULL,@stale,1,N'TechnicalEvent',DATEADD(DAY,-12,@today)),
(@u,N'ACCP.TO',N'ACCP.TO',N'CAD',N'TE:BULLISH_CONFIRMATION',N'Advisory',N'Buy',DATEADD(DAY,-1,@today),DATEADD(DAY,-1,@now),21.55,NULL,N'TechnicalAnalysis',N'Live',N'TECH-STATUS-1',N'TE:BULLISH_CONFIRMATION|ACCP.TO|T5',NULL,
 N'{"status":"BullishConfirmation","previousStatus":"NeutralConsolidating","reason":"Confirmed breakout confirmed with no active breakdown.","indicators":["RSI 57.4"],"conflicts":[]}',
 N'N/A',N'Verified',N'Active',NULL,NULL,@now,1,N'TechnicalEvent',DATEADD(DAY,-1,@today)),
(@u,N'ACCS.TO',N'ACCS.TO',N'CAD',N'TE:BULLISH_CONFIRMATION',N'Advisory',N'Buy',DATEADD(DAY,-8,@today),DATEADD(DAY,-8,@now),30.00,NULL,N'TechnicalAnalysis',N'Live',N'TECH-STATUS-1',N'TE:BULLISH_CONFIRMATION|ACCS.TO|T6',DATEADD(DAY,-4,@today),
 N'{"status":"BullishConfirmation","reason":"Confirmed breakout.","indicators":["RSI 60.0"],"conflicts":[]}',
 N'N/A',N'Verified',N'Invalidated',DATEADD(DAY,-4,@now),N'Replaced by Bearish / Trend Damage',DATEADD(DAY,-4,@now),1,N'TechnicalEvent',DATEADD(DAY,-8,@today)),
(@u,N'ACCS.TO',N'ACCS.TO',N'CAD',N'TE:BEARISH_TREND_DAMAGE',N'Advisory',N'Sell',DATEADD(DAY,-4,@today),DATEADD(DAY,-4,@now),27.50,NULL,N'TechnicalAnalysis',N'Live',N'TECH-STATUS-1',N'TE:BEARISH_TREND_DAMAGE|ACCS.TO|T7',NULL,
 N'{"status":"BearishTrendDamage","previousStatus":"BullishConfirmation","reason":"Fibonacci Trend Damage: price is below the damage level.","indicators":["RSI 38.0"],"conflicts":[]}',
 N'N/A',N'Verified',N'Active',NULL,NULL,@now,1,N'TechnicalEvent',DATEADD(DAY,-4,@today));
UPDATE a SET SupersededByEventId = b.Id FROM dbo.SignalAuditEvents a JOIN dbo.SignalAuditEvents b ON b.EpisodeKey = N'TE:BEARISH_TREND_DAMAGE|ACCS.TO|T7' WHERE a.EpisodeKey = N'TE:BULLISH_CONFIRMATION|ACCS.TO|T6';

-- Investment Recommendations
INSERT INTO dbo.SignalAuditEvents (UserId,Symbol,AnalysisSymbol,Currency,SignalType,SignalCategory,Direction,SignalDate,CapturedAtUtc,SignalPrice,Role,Source,Origin,RuleVersion,EpisodeKey,ContextJson,MyAction,MyActionNote,MyActionUpdatedUtc,LinkedTransactionId,EligibilityStatus,Status,StatusChangedAtUtc,StatusReason,LastValidatedAtUtc,PerformanceAudited,RecordKind)
VALUES
(@u,N'ACCP.TO',N'ACCP.TO',N'CAD',N'FA:STARTER ENTRY',N'Entry',N'Buy',DATEADD(DAY,-1,@today),DATEADD(DAY,-1,@now),21.55,N'Core',N'Watchlist',N'Live',N'final-action-v1',N'FA:STARTER ENTRY|ACCP.TO|R1',
 N'{"finalAction":"STARTER ENTRY","finalActionReason":"Entry-ready: confirmed structure with room in the position limit.","trendSetup":"Constructive","baseAction":"Confirmed Buy Signal","rsi":57.4}',
 N'Pending',NULL,NULL,NULL,N'Verified',N'Active',NULL,NULL,@now,1,N'Recommendation'),
(@u,N'ACCA.TO',N'ACCA.TO',N'CAD',N'FA:ADD/STAGED ENTRY',N'Entry',N'Buy',DATEADD(DAY,-6,@today),DATEADD(DAY,-6,@now),44.10,N'Strategic',N'Portfolio',N'Live',N'final-action-v1',N'FA:ADD/STAGED ENTRY|ACCA.TO|R2',
 N'{"finalAction":"ADD/STAGED ENTRY","finalActionReason":"Below target weight with confirmed support.","rsi":49.0}',
 N'Actioned',N'Bought a first tranche',DATEADD(DAY,-5,@now),@tx,N'Verified',N'Acted',DATEADD(DAY,-5,@now),N'Actioned by investor',DATEADD(DAY,-5,@now),1,N'Recommendation');

-- Legacy rows (RecordKind NULL)
INSERT INTO dbo.SignalAuditEvents (UserId,Symbol,AnalysisSymbol,Currency,SignalType,SignalCategory,Direction,SignalDate,CapturedAtUtc,SignalPrice,Score,Role,Source,Origin,RuleVersion,EpisodeKey,EpisodeEndedDate,ContextJson,MyAction,MyActionNote,MyActionUpdatedUtc,LinkedTransactionId,EligibilityStatus,Status,StatusChangedAtUtc,StatusReason,LastValidatedAtUtc,PerformanceAudited)
VALUES
(@u,N'ACCL.TO',N'ACCL.TO',N'CAD',N'PRIORITY_CANDIDATE',N'Entry',N'Buy',DATEADD(DAY,-30,@today),DATEADD(DAY,-30,@now),28.71,78,N'Core',N'Watchlist',N'Live',N'priority-score-v1',N'PC|ACCL.TO|L1',NULL,
 N'{"score":{"total":78,"portfolioNeed":20,"technical":25,"fundamental":20,"risk":13,"badge":"HIGH_PRIORITY"},"trendShift":"Bullish Shift","rsi":44.2}',
 N'Actioned',N'Followed the score',DATEADD(DAY,-29,@now),@tx,N'Unverified',N'Acted',DATEADD(DAY,-29,@now),N'Actioned by investor',DATEADD(DAY,-29,@now),1),
(@u,N'ACCM.TO',N'ACCM.TO',N'CAD',N'FA:CUT LOSS/EXIT',N'TrimExit',N'Sell',DATEADD(DAY,-20,@today),DATEADD(DAY,-20,@now),12.00,NULL,N'Core',N'Portfolio',N'Live',N'final-action-v1',N'FA:CUT LOSS/EXIT|ACCM.TO|L2',DATEADD(DAY,-15,@today),
 N'{"finalAction":"CUT LOSS/EXIT"}',N'Pending',NULL,NULL,NULL,N'Unverified',N'Invalidated',DATEADD(DAY,-15,@now),N'FINAL ACTION changed to HOLD',DATEADD(DAY,-16,@now),1),
(@u,N'ACCN.TO',N'ACCN.TO',N'CAD',N'PRIORITY_CANDIDATE',N'Entry',N'Buy',DATEADD(DAY,-7,@today),DATEADD(DAY,-7,@now),19.90,80,N'Strategic',N'Watchlist',N'Live',N'priority-score-v1',N'PC|ACCN.TO|L3',NULL,
 N'{"score":{"total":80,"portfolioNeed":22,"technical":26,"fundamental":19,"risk":13,"badge":"HIGH_PRIORITY"},"rsi":47.0}',
 N'Pending',NULL,NULL,NULL,N'Unverified',N'Active',NULL,NULL,@now,1);

-- Technical history baseline for ACCB.TO
INSERT INTO dbo.TechnicalStatusHistories (UserId,Symbol,AnalysisSymbol,SessionDate,Status,Price,Reason,CapturedAtUtc)
VALUES (@u,N'ACCB.TO',N'ACCB.TO',DATEADD(DAY,-4,@today),N'NeutralConsolidating',20.8,N'baseline',@now),
       (@u,N'ACCB.TO',N'ACCB.TO',DATEADD(DAY,-3,@today),N'BullishConfirmation',21.4,N'confirmed',@now);
COMMIT TRANSACTION;
PRINT 'PM-028 acceptance data seeded.';

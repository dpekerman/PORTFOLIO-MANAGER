using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using PortfolioManager.Api.Models;
using PortfolioManager.Api.Services;

namespace PortfolioManager.Api.Data;

public class AppDbContext(DbContextOptions<AppDbContext> options) : IdentityDbContext<ApplicationUser>(options)
{
    public DbSet<AccountType> AccountTypes => Set<AccountType>();

    public override async Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken ct = default)
    {
        if (!AccountTypeWriteGuard.NeedsValidation(this))
            return await base.SaveChangesAsync(acceptAllChangesOnSuccess, ct);
        await using var tx = await AccountTypeWriteGuard.BeginAsync(this, ct);
        await AccountTypeWriteGuard.ValidateAsync(this, ct);
        var count = await base.SaveChangesAsync(acceptAllChangesOnSuccess, ct);
        if (tx is not null) await tx.CommitAsync(ct);
        return count;
    }

    public DbSet<PortfolioItem> PortfolioItems => Set<PortfolioItem>();
    public DbSet<WatchlistItem> WatchlistItems => Set<WatchlistItem>();
    public DbSet<AdhocAnalysisSession> AdhocAnalysisSessions => Set<AdhocAnalysisSession>();
    public DbSet<CashItem> CashItems => Set<CashItem>();
    public DbSet<OptionItem> OptionItems => Set<OptionItem>();
    public DbSet<DailySignal> DailySignals => Set<DailySignal>();
    public DbSet<StagedSignal> StagedSignals => Set<StagedSignal>();
    public DbSet<AllocationRiskTarget> AllocationRiskTargets => Set<AllocationRiskTarget>();
    public DbSet<AllocationSectorTarget> AllocationSectorTargets => Set<AllocationSectorTarget>();
    public DbSet<SinglePositionLimit> SinglePositionLimits => Set<SinglePositionLimit>();
    public DbSet<ValueScreenerSnapshot> ValueScreenerSnapshots => Set<ValueScreenerSnapshot>();
    public DbSet<ValueScreenerScheduleConfig> ValueScreenerScheduleConfigs => Set<ValueScreenerScheduleConfig>();
    public DbSet<PortfolioValueHistory> PortfolioValueHistories => Set<PortfolioValueHistory>();
    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();
    public DbSet<RsiScanSnapshot> RsiScanSnapshots => Set<RsiScanSnapshot>();
    public DbSet<UserPreference> UserPreferences => Set<UserPreference>();
    public DbSet<PortfolioSnapshot> PortfolioSnapshots => Set<PortfolioSnapshot>();
    public DbSet<WatchlistSnapshot> WatchlistSnapshots => Set<WatchlistSnapshot>();
    public DbSet<DashboardSnapshot> DashboardSnapshots => Set<DashboardSnapshot>();
    public DbSet<SectorIndustryConfig> SectorIndustryConfigs => Set<SectorIndustryConfig>();
    public DbSet<TransactionContextSnapshot> TransactionContextSnapshots => Set<TransactionContextSnapshot>();
    public DbSet<TechnicalChannel> TechnicalChannels => Set<TechnicalChannel>();
    public DbSet<MarketLeadershipTracker> MarketLeadershipTrackers => Set<MarketLeadershipTracker>();
    public DbSet<SecurityAnalysisMapping> SecurityAnalysisMappings => Set<SecurityAnalysisMapping>();
    public DbSet<CashLedgerSettings> CashLedgerSettings => Set<CashLedgerSettings>();
    public DbSet<UnlinkedTradeBaseline> UnlinkedTradeBaselines => Set<UnlinkedTradeBaseline>();
    public DbSet<AutomationRunLog> AutomationRunLogs => Set<AutomationRunLog>();
    public DbSet<AutomationNotificationRecord> AutomationNotificationRecords => Set<AutomationNotificationRecord>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();
    public DbSet<SignalAuditEvent> SignalAuditEvents => Set<SignalAuditEvent>();
    public DbSet<TechnicalStatusHistory> TechnicalStatusHistories => Set<TechnicalStatusHistory>();
    public DbSet<TransactionFinalActionSnapshot> TransactionFinalActionSnapshots => Set<TransactionFinalActionSnapshot>();
    public DbSet<TradeEpisode> TradeEpisodes => Set<TradeEpisode>();
    public DbSet<RiskPlan> RiskPlans => Set<RiskPlan>();
    public DbSet<BrokerStopRecord> BrokerStopRecords => Set<BrokerStopRecord>();
    public DbSet<SwingPriceAlert> SwingPriceAlerts => Set<SwingPriceAlert>();
    public DbSet<SwingAlertCheckRun> SwingAlertCheckRuns => Set<SwingAlertCheckRun>();
    public DbSet<SwingQuoteObservation> SwingQuoteObservations => Set<SwingQuoteObservation>();
    public DbSet<RiskAuditEvent> RiskAuditEvents => Set<RiskAuditEvent>();
    public DbSet<IndexConstituent> IndexConstituents => Set<IndexConstituent>();
    public DbSet<SectorBenchmarkMapping> SectorBenchmarkMappings => Set<SectorBenchmarkMapping>();
    public DbSet<OpportunitySnapshot> OpportunitySnapshots => Set<OpportunitySnapshot>();
    public DbSet<OpportunityRefreshState> OpportunityRefreshStates => Set<OpportunityRefreshState>();
    public DbSet<SymbolDataIssue> SymbolDataIssues => Set<SymbolDataIssue>();
    public DbSet<TradingDecisionPlan> TradingDecisionPlans => Set<TradingDecisionPlan>();
    public DbSet<TradingDecisionTechnicalSnapshot> TradingDecisionTechnicalSnapshots => Set<TradingDecisionTechnicalSnapshot>();
    public DbSet<TradingDecisionMonitorState> TradingDecisionMonitorStates => Set<TradingDecisionMonitorState>();
    public DbSet<TradingDecisionMonitorEvent> TradingDecisionMonitorEvents => Set<TradingDecisionMonitorEvent>();
    public DbSet<TradingDecisionMonitorRun> TradingDecisionMonitorRuns => Set<TradingDecisionMonitorRun>();
    public DbSet<TradingDecisionNotificationDelivery> TradingDecisionNotificationDeliveries => Set<TradingDecisionNotificationDelivery>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.Entity<AccountType>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Name).IsRequired().HasMaxLength(120);
            entity.Property(x => x.NormalizedName).IsRequired().HasMaxLength(120);
            entity.Property(x => x.Version).IsConcurrencyToken();
            entity.HasIndex(x => x.NormalizedName).IsUnique();
            var names = new[] { "TFSA_L_RBC", "TFSA_L_TD", "TFSA_D_TD", "Margin_L_TD", "Margin_L_RBC", "Margin_D_TD", "Corp_TD" };
            entity.HasData(names.Select((name, i) => new AccountType
            {
                Id = i + 1, Name = name, NormalizedName = AccountTypeService.Normalize(name),
                Version = Guid.Parse($"00000000-0000-0000-0000-{i + 1:000000000000}")
            }));
        });
        modelBuilder.Entity<PortfolioItem>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.Property(e => e.UserId).HasMaxLength(450);
            entity.Property(e => e.Symbol).IsRequired().HasMaxLength(20);
            entity.Property(e => e.CompanyName).IsRequired().HasMaxLength(200);
            entity.Property(e => e.Shares).HasColumnType("decimal(18,6)");
            entity.Property(e => e.AverageCostBasis).HasColumnType("decimal(18,4)");
            entity.Property(e => e.Sector).HasMaxLength(100).HasDefaultValue("");
            entity.Property(e => e.Industry).HasMaxLength(100).HasDefaultValue("");
            entity.Property(e => e.SectorIsOverridden).HasDefaultValue(false);
            entity.Property(e => e.IsManual).HasDefaultValue(false);
            entity.Property(e => e.ManualMarketValue).HasColumnType("decimal(18,4)");
            entity.Property(e => e.TransactionType).HasMaxLength(10);
            entity.Property(e => e.AccountType).HasMaxLength(120);
            entity.Property(e => e.ClosingPrice).HasColumnType("decimal(18,4)");
            entity.Property(e => e.HoldingRole).HasMaxLength(20);
            entity.Property(e => e.DecisionSource).HasMaxLength(50);
            entity.Property(e => e.DecisionSourceClosed).HasMaxLength(50);
            entity.HasIndex(e => e.Symbol); // non-unique: same ticker can exist across multiple accounts
        });

        modelBuilder.Entity<CashItem>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.Property(e => e.UserId).HasMaxLength(450);
            entity.Property(e => e.Description).IsRequired().HasMaxLength(200).HasDefaultValue("CASH");
            entity.Property(e => e.Amount).HasColumnType("decimal(18,4)");
            entity.Property(e => e.AccountType).HasMaxLength(120);
            entity.Property(e => e.TransactionDate).IsRequired(false);
            entity.Property(e => e.CashFlowType).HasMaxLength(30);
            // At most one OpeningBalance per account+date â€” prevents accidental double-counted cash
            // (same filtered-unique-index pattern already used for DailySignals below).
            entity.HasIndex(e => new { e.AccountType, e.TransactionDate })
                .IsUnique()
                .HasFilter("[CashFlowType] = 'OpeningBalance'")
                .HasDatabaseName("IX_CashItems_Account_OpeningBalance");
            entity.Property(e => e.SourceType).HasMaxLength(20);
            // A trade leg can be linked to at most one cash row â€” DB-level guard against double-counted cash.
            entity.HasIndex(e => new { e.SourceType, e.SourceItemId })
                .IsUnique()
                .HasFilter("[SourceType] IS NOT NULL")
                .HasDatabaseName("IX_CashItems_TradeLink");
        });

        modelBuilder.Entity<CashLedgerSettings>(entity =>
        {
            entity.HasKey(e => e.Id);
        });

        modelBuilder.Entity<UnlinkedTradeBaseline>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.Property(e => e.SourceType).IsRequired().HasMaxLength(20);
            entity.Property(e => e.Symbol).IsRequired().HasMaxLength(20);
            entity.Property(e => e.Label).IsRequired().HasMaxLength(200);
            entity.Property(e => e.Amount).HasColumnType("decimal(18,2)");
            entity.Property(e => e.AccountType).HasMaxLength(120);
            entity.Property(e => e.Fingerprint).IsRequired().HasMaxLength(200);
            entity.Property(e => e.Note).IsRequired().HasMaxLength(200);
            entity.HasIndex(e => new { e.SourceType, e.SourceItemId }).IsUnique();
        });

        modelBuilder.Entity<WatchlistItem>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.Property(e => e.UserId).HasMaxLength(450);
            entity.Property(e => e.Symbol).IsRequired().HasMaxLength(20);
            entity.Property(e => e.Notes).HasMaxLength(500).HasDefaultValue("");
            entity.Property(e => e.Role).HasMaxLength(20).HasDefaultValue("Strategic");
            entity.Property(e => e.IsFavorite).HasDefaultValue(false);
            entity.Property(e => e.EarningsDate).IsRequired(false);
            entity.Property(e => e.WatchlistTier).HasMaxLength(20).HasDefaultValue("Strategic");
            // Per-user duplicate symbols allowed â€” composite unique index (Symbol, UserId)
            entity.HasIndex(e => new { e.Symbol, e.UserId }).IsUnique();
        });

        modelBuilder.Entity<SecurityAnalysisMapping>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.Property(e => e.TradingTicker).IsRequired().HasMaxLength(20);
            entity.Property(e => e.UnderlyingTicker).HasMaxLength(20);
            entity.Property(e => e.UnderlyingMarket).HasMaxLength(10);
            entity.Property(e => e.UserId).HasMaxLength(450);
            entity.Property(e => e.DetectionDetail).HasMaxLength(500);
            entity.HasIndex(e => new { e.TradingTicker, e.UserId });
            entity.HasIndex(e => e.UnderlyingTicker);
            entity.HasData(
                new SecurityAnalysisMapping
                {
                    Id = -1,
                    TradingTicker = "SPGI.TO",
                    UnderlyingTicker = "SPGI",
                    UnderlyingMarket = "US",
                    UseUnderlyingForAnalysis = true,
                    ResolutionStatus = UnderlyingResolutionStatus.Resolved,
                    MappingSource = SecurityAnalysisMappingSource.AUTO,
                    DetectionDetail = "Managed CDR reference data",
                    CreatedAt = DateTime.UnixEpoch,
                    UpdatedAt = DateTime.UnixEpoch,
                },
                new SecurityAnalysisMapping
                {
                    Id = -2,
                    TradingTicker = "DIS.TO",
                    UnderlyingTicker = "DIS",
                    UnderlyingMarket = "US",
                    UseUnderlyingForAnalysis = true,
                    ResolutionStatus = UnderlyingResolutionStatus.Resolved,
                    MappingSource = SecurityAnalysisMappingSource.AUTO,
                    DetectionDetail = "Managed CDR reference data",
                    CreatedAt = DateTime.UnixEpoch,
                    UpdatedAt = DateTime.UnixEpoch,
                },
                new SecurityAnalysisMapping
                {
                    Id = -3,
                    TradingTicker = "MU.TO",
                    UnderlyingTicker = "MU",
                    UnderlyingMarket = "US",
                    UseUnderlyingForAnalysis = true,
                    ResolutionStatus = UnderlyingResolutionStatus.Resolved,
                    MappingSource = SecurityAnalysisMappingSource.AUTO,
                    DetectionDetail = "Managed CDR reference data",
                    CreatedAt = DateTime.UnixEpoch,
                    UpdatedAt = DateTime.UnixEpoch,
                });
        });

        modelBuilder.Entity<AdhocAnalysisSession>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.Property(e => e.SessionKey).IsRequired().HasMaxLength(100).HasDefaultValue("default");
            entity.Property(e => e.Symbols).IsRequired().HasDefaultValue("[]");
            entity.Property(e => e.OversoldThreshold).HasColumnType("decimal(5,2)").HasDefaultValue(30m);
            entity.Property(e => e.OverboughtThreshold).HasColumnType("decimal(5,2)").HasDefaultValue(75m);
            entity.Property(e => e.LogicMode).HasMaxLength(20).HasDefaultValue("Legacy");
            entity.HasIndex(e => new { e.SessionKey, e.UpdatedAt });
        });

        modelBuilder.Entity<OptionItem>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.Property(e => e.UserId).HasMaxLength(450);
            entity.Property(e => e.UnderlyingTicker).IsRequired().HasMaxLength(20);
            entity.Property(e => e.PositionType).IsRequired().HasMaxLength(10);
            entity.Property(e => e.Strike).HasColumnType("decimal(18,4)");
            entity.Property(e => e.Premium).HasColumnType("decimal(18,4)");
            entity.Property(e => e.MarketPrice).HasColumnType("decimal(18,4)");
            entity.Property(e => e.TransactionType).HasMaxLength(10);
            entity.Property(e => e.AccountType).HasMaxLength(120);
            entity.Property(e => e.ClosingPrice).HasColumnType("decimal(18,4)");
            entity.Property(e => e.DecisionSource).HasMaxLength(50);
            entity.Property(e => e.DecisionSourceClosed).HasMaxLength(50);
        });

        modelBuilder.Entity<DailySignal>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Symbol).IsRequired().HasMaxLength(20);
            entity.Property(e => e.CompanyName).HasMaxLength(200).HasDefaultValue("");
            entity.Property(e => e.ScanType).IsRequired().HasMaxLength(20);
            entity.Property(e => e.SignalType).IsRequired().HasMaxLength(30);
            entity.Property(e => e.Rsi).HasColumnType("decimal(7,4)");
            entity.Property(e => e.Price).HasColumnType("decimal(18,4)");
            entity.Property(e => e.TriggerDetails).HasMaxLength(1000).HasDefaultValue("");
            entity.Property(e => e.SignalDate).IsRequired().HasMaxLength(10);
            entity.Property(e => e.TradingDate).HasMaxLength(10);
            entity.Property(e => e.ScannedAt);
            entity.Property(e => e.RuleVersion).HasMaxLength(20).HasDefaultValue("Legacy");
            entity.Property(e => e.SignalState).HasMaxLength(30).HasDefaultValue("Active");
            entity.Property(e => e.PreviousSignalState).HasMaxLength(30).IsRequired(false);
            entity.Property(e => e.Sector).HasMaxLength(100).HasDefaultValue("");
            entity.Property(e => e.ReversalProbability).HasMaxLength(20).HasDefaultValue("");
            entity.Property(e => e.VolumeSignal).HasMaxLength(30).HasDefaultValue("");
            entity.Property(e => e.TrendShift).HasMaxLength(50);
            entity.Property(e => e.RsiDelta1D).HasColumnType("decimal(18,4)");
            entity.Property(e => e.EntryPrice).HasColumnType("decimal(18,4)");
            entity.Property(e => e.StopLossPrice).HasColumnType("decimal(18,4)");
            entity.Property(e => e.RiskPerShare).HasColumnType("decimal(18,4)");
            entity.Property(e => e.PositionSizingShares).HasColumnType("decimal(18,6)");
            entity.Property(e => e.PositionSizingRiskAmount).HasColumnType("decimal(18,4)");
            entity.Property(e => e.PositionSizingPositionValue).HasColumnType("decimal(18,4)");
            entity.Property(e => e.PositionSizingLimitingReason).HasMaxLength(200);
            entity.Property(e => e.Sma200).HasColumnType("decimal(18,4)");
            entity.Property(e => e.Ema9AtEntry).HasColumnType("decimal(18,4)");
            entity.Property(e => e.Fib61_8AtSignal).HasColumnType("decimal(18,4)");
            entity.Property(e => e.FibZoneAtSignal).HasMaxLength(30);
            entity.Property(e => e.FibStatusAtSignal).HasMaxLength(30);
            entity.Property(e => e.AnalysisTicker).HasMaxLength(20);
            entity.Property(e => e.AnalysisCurrency).HasMaxLength(10);
            entity.HasIndex(e => e.Symbol);
            entity.HasIndex(e => e.SignalDate);
            entity.HasIndex(e => new { e.Symbol, e.SignalDate });
            entity.HasIndex(e => new { e.Symbol, e.ScanType, e.SignalType, e.TradingDate })
                .IsUnique()
                .HasFilter("[TradingDate] IS NOT NULL");
        });

        modelBuilder.Entity<StagedSignal>(entity =>
        {
            entity.HasKey(e => e.StagedId);
            entity.Property(e => e.Symbol).IsRequired().HasMaxLength(20);
            entity.Property(e => e.ScanType).IsRequired().HasMaxLength(20);
            entity.Property(e => e.BasePrice).HasColumnType("decimal(18,4)");
            entity.Property(e => e.BaseRsi).HasColumnType("decimal(18,4)");
            entity.Property(e => e.BaseHigh).HasColumnType("decimal(18,4)");
            entity.Property(e => e.BaseLow).HasColumnType("decimal(18,4)");
            entity.Property(e => e.PreviousPrice).HasColumnType("decimal(18,4)");
            entity.Property(e => e.PreviousRsi).HasColumnType("decimal(18,4)");
            entity.Property(e => e.CurrentPrice).HasColumnType("decimal(18,4)");
            entity.Property(e => e.CurrentRsi).HasColumnType("decimal(18,4)");
            entity.Property(e => e.RsiDelta1D).HasColumnType("decimal(18,4)");
            entity.Property(e => e.ExtremeLow).HasColumnType("decimal(18,4)");
            entity.Property(e => e.ExtremeHigh).HasColumnType("decimal(18,4)");
            entity.Property(e => e.IsActiveWatch).HasDefaultValue(true);
            entity.HasIndex(e => e.Symbol);
            entity.HasIndex(e => e.IsActiveWatch);
        });

        modelBuilder.Entity<TechnicalChannel>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Ticker).IsRequired().HasMaxLength(20);
            entity.Property(e => e.Timeframe).IsRequired().HasMaxLength(10);
            entity.Property(e => e.Direction).IsRequired().HasMaxLength(20);
            entity.Property(e => e.ChannelState).IsRequired().HasMaxLength(30);
            entity.Property(e => e.Slope).HasColumnType("decimal(18,8)");
            entity.Property(e => e.LowerRailCurrent).HasColumnType("decimal(18,4)");
            entity.Property(e => e.UpperRailCurrent).HasColumnType("decimal(18,4)");
            entity.Property(e => e.DistanceToLowerRailPercent).HasColumnType("decimal(18,4)");
            entity.Property(e => e.DistanceToLowerRailATR).HasColumnType("decimal(18,4)");
            entity.Property(e => e.NearestOpenGapAbove).HasColumnType("decimal(18,4)");
            entity.Property(e => e.NearestOpenGapBelow).HasColumnType("decimal(18,4)");
            entity.Property(e => e.DistanceToGapAbovePercent).HasColumnType("decimal(18,4)");
            entity.Property(e => e.DistanceToGapBelowPercent).HasColumnType("decimal(18,4)");
            entity.HasIndex(e => new { e.Ticker, e.Timeframe }).IsUnique();
        });

        modelBuilder.Entity<AllocationRiskTarget>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Role).IsRequired().HasMaxLength(30);
            entity.Property(e => e.TargetPct).HasColumnType("decimal(5,2)");
        });

        modelBuilder.Entity<AllocationSectorTarget>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Sector).IsRequired().HasMaxLength(100);
            entity.Property(e => e.TargetPct).HasColumnType("decimal(5,2)");
        });

        modelBuilder.Entity<SinglePositionLimit>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Role).IsRequired().HasMaxLength(30);
            entity.Property(e => e.TargetPct).HasColumnType("decimal(5,2)");
        });

        modelBuilder.Entity<ValueScreenerSnapshot>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Origin).IsRequired().HasMaxLength(20);
            entity.Property(e => e.ResultsJson).IsRequired().HasDefaultValue("[]");
            entity.HasIndex(e => new { e.Origin, e.RunAt });
        });

        modelBuilder.Entity<ValueScreenerScheduleConfig>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.Property(e => e.ScheduledTimeEt).IsRequired().HasMaxLength(10).HasDefaultValue("17:00");
            entity.Property(e => e.Enabled).HasDefaultValue(true);
        });

        modelBuilder.Entity<SectorIndustryConfig>(entity =>
        {
            entity.HasKey(e => e.Id);
            // Single-row upsert table â€” Id is always explicitly 1, never auto-generated
            entity.Property(e => e.Id).ValueGeneratedNever();
            entity.Property(e => e.SectorsJson).IsRequired().HasDefaultValue("[]");
            entity.Property(e => e.IndustriesJson).IsRequired().HasDefaultValue("[]");
            entity.Property(e => e.DecisionSourcesJson).IsRequired().HasDefaultValue("[]");
        });

        modelBuilder.Entity<PortfolioValueHistory>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.Property(e => e.RecordedDate).IsRequired().HasMaxLength(10);
            entity.Property(e => e.TotalValue).HasColumnType("decimal(18,4)");
            entity.Property(e => e.StocksValue).HasColumnType("decimal(18,4)");
            entity.Property(e => e.CashValue).HasColumnType("decimal(18,4)");
            entity.Property(e => e.OptionsValue).HasColumnType("decimal(18,4)");
            entity.HasIndex(e => e.RecordedDate);
        });

        modelBuilder.Entity<RefreshToken>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Token).IsRequired().HasMaxLength(64); // hex-encoded SHA-256
            entity.HasIndex(e => e.Token).IsUnique();
            entity.HasOne(e => e.User)
                  .WithMany()
                  .HasForeignKey(e => e.UserId)
                  .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<RsiScanSnapshot>(entity =>
        {
            entity.HasKey(e => e.Id);
            // Single-row upsert table â€” Id is always explicitly 1, never auto-generated
            entity.Property(e => e.Id).ValueGeneratedNever();
            entity.Property(e => e.SnapshotJson).IsRequired().HasDefaultValue("{}");
        });

        modelBuilder.Entity<UserPreference>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.Property(e => e.UserId).IsRequired().HasMaxLength(450);
            entity.Property(e => e.PreferenceKey).IsRequired().HasMaxLength(100);
            entity.Property(e => e.PreferenceValue).IsRequired().HasDefaultValue("");
            entity.HasIndex(e => new { e.UserId, e.PreferenceKey }).IsUnique();
        });

        modelBuilder.Entity<TradingDecisionPlan>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.Property(e => e.UserId).IsRequired().HasMaxLength(450);
            entity.Property(e => e.Symbol).IsRequired().HasMaxLength(20);
            entity.Property(e => e.CompanyName).IsRequired().HasMaxLength(200);
            entity.Property(e => e.AnalysisSymbol).HasMaxLength(20);
            entity.Property(e => e.AnalysisMarket).HasMaxLength(40);
            entity.Property(e => e.AnalysisCurrency).HasMaxLength(10);
            entity.Property(e => e.IdentityStatus).IsRequired().HasMaxLength(30);
            entity.Property(e => e.IdentityDetail).HasMaxLength(500);
            entity.Property(e => e.Role).IsRequired().HasMaxLength(20);
            entity.Property(e => e.Intent).IsRequired().HasMaxLength(20);
            entity.Property(e => e.ManualAction).IsRequired().HasMaxLength(120);
            entity.Property(e => e.EntryPrice).HasPrecision(18, 4);
            entity.Property(e => e.EntryDirection).HasMaxLength(4);
            entity.Property(e => e.TargetPrice).HasPrecision(18, 4);
            entity.Property(e => e.TargetDirection).HasMaxLength(4);
            entity.Property(e => e.StopPrice).HasPrecision(18, 4);
            entity.Property(e => e.StopDirection).HasMaxLength(4);
            entity.Property(e => e.Currency).IsRequired().HasMaxLength(3);
            entity.Property(e => e.Percentage).HasPrecision(9, 4);
            entity.Property(e => e.Quantity).HasPrecision(18, 4);
            entity.Property(e => e.NextCondition).HasMaxLength(500);
            entity.Property(e => e.Notes).HasMaxLength(2000);
            entity.Property(e => e.ArchiveReason).HasMaxLength(500);
            entity.Property(e => e.RelationshipKey).HasMaxLength(100);
            entity.Property(e => e.LastQuotePrice).HasPrecision(18, 4);
            entity.Property(e => e.LastQuoteChangePct).HasPrecision(18, 4);
            entity.Property(e => e.LastQuoteCurrency).HasMaxLength(3);
            entity.Property(e => e.LastQuoteMarketState).HasMaxLength(40);
            entity.Property(e => e.RowVersion).IsRowVersion();
            entity.HasIndex(e => new { e.UserId, e.IsActive, e.UpdatedAtUtc });
            entity.HasIndex(e => new { e.UserId, e.RelationshipKey });
            // One active plan per user and listing; the symbol keeps its exchange suffix, so a CDR and its underlying differ.
            entity.HasIndex(e => new { e.UserId, e.Symbol })
                .IsUnique()
                .HasFilter("[IsActive] = 1");
            entity.HasOne(e => e.RelatedPlan)
                .WithMany()
                .HasForeignKey(e => e.RelatedPlanId)
                .OnDelete(DeleteBehavior.NoAction);
            entity.ToTable(tb => tb.HasCheckConstraint(
                "CK_TradingDecisionPlans_Prices",
                "([EntryPrice] IS NULL OR [EntryPrice] > 0) AND ([TargetPrice] IS NULL OR [TargetPrice] > 0) AND ([StopPrice] IS NULL OR [StopPrice] > 0)"));
            entity.ToTable(tb => tb.HasCheckConstraint(
                "CK_TradingDecisionPlans_Sizing",
                "([Percentage] IS NULL OR ([Percentage] > 0 AND [Percentage] <= 100)) AND ([Quantity] IS NULL OR [Quantity] > 0)"));
            entity.ToTable(tb => tb.HasCheckConstraint(
                "CK_TradingDecisionPlans_PersonalDirections",
                "([EntryDirection] IS NULL OR [EntryDirection] IN ('Up','Down')) AND ([TargetDirection] IS NULL OR [TargetDirection] IN ('Up','Down')) AND ([StopDirection] IS NULL OR [StopDirection] IN ('Up','Down')) AND ([EntryPrice] IS NOT NULL OR [EntryDirection] IS NULL) AND ([TargetPrice] IS NOT NULL OR [TargetDirection] IS NULL) AND ([StopPrice] IS NOT NULL OR [StopDirection] IS NULL)"));
        });

        modelBuilder.Entity<TradingDecisionTechnicalSnapshot>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.Property(e => e.UserId).IsRequired().HasMaxLength(450);
            entity.Property(e => e.Symbol).IsRequired().HasMaxLength(20);
            entity.Property(e => e.AnalysisSymbol).HasMaxLength(20);
            entity.Property(e => e.AnalysisMarket).HasMaxLength(40);
            entity.Property(e => e.AnalysisCurrency).HasMaxLength(10);
            entity.Property(e => e.Status).IsRequired().HasMaxLength(30);
            entity.Property(e => e.EvidenceVersion).IsRequired().HasMaxLength(80);
            entity.Property(e => e.InputHash).IsRequired().HasMaxLength(64);
            entity.Property(e => e.SnapshotJson).IsRequired();
            entity.Property(e => e.ErrorSummary).HasMaxLength(1000);
            entity.HasIndex(e => new { e.UserId, e.Symbol, e.EvidenceSession, e.InputHash })
                .IsUnique();
            entity.HasIndex(e => new { e.UserId, e.Symbol, e.EvidenceSession }).IsDescending(false, false, true);
        });

        modelBuilder.Entity<TradingDecisionMonitorState>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.Property(e => e.MonitorKey).IsRequired().HasMaxLength(64);
            entity.Property(e => e.UserId).IsRequired().HasMaxLength(450);
            entity.Property(e => e.Symbol).IsRequired().HasMaxLength(20);
            entity.Property(e => e.CompanyName).IsRequired().HasMaxLength(200);
            entity.Property(e => e.Exchange).IsRequired().HasMaxLength(20);
            entity.Property(e => e.Currency).IsRequired().HasMaxLength(3);
            entity.Property(e => e.SourceType).IsRequired().HasMaxLength(20);
            entity.Property(e => e.LevelKey).IsRequired().HasMaxLength(120);
            entity.Property(e => e.LevelKind).IsRequired().HasMaxLength(40);
            entity.Property(e => e.Classification).IsRequired().HasMaxLength(30);
            entity.Property(e => e.Label).IsRequired().HasMaxLength(120);
            entity.Property(e => e.PriceBasis).IsRequired().HasMaxLength(30);
            entity.Property(e => e.LowerPrice).HasPrecision(18, 4);
            entity.Property(e => e.UpperPrice).HasPrecision(18, 4);
            entity.Property(e => e.AnchorPrice).HasPrecision(18, 4);
            entity.Property(e => e.Atr).HasPrecision(18, 4);
            entity.Property(e => e.LastObservedPrice).HasPrecision(18, 4);
            entity.Property(e => e.TriggerDirection).IsRequired().HasMaxLength(10);
            entity.Property(e => e.PolicyVersion).IsRequired().HasMaxLength(80);
            entity.Property(e => e.EpisodeKey).IsRequired().HasMaxLength(120);
            entity.Property(e => e.PreviousState).IsRequired().HasMaxLength(30);
            entity.Property(e => e.CurrentState).IsRequired().HasMaxLength(30);
            entity.Property(e => e.LastEventKey).HasMaxLength(64);
            entity.Property(e => e.ApplicationFinalAction).HasMaxLength(160);
            entity.Property(e => e.ApplicationFinalActionId).HasMaxLength(80);
            entity.Property(e => e.ManualIntent).HasMaxLength(20);
            entity.Property(e => e.ManualAction).HasMaxLength(120);
            entity.Property(e => e.ManualNextCondition).HasMaxLength(500);
            entity.Property(e => e.ManualNotes).HasMaxLength(2000);
            entity.Property(e => e.RowVersion).IsRowVersion();
            entity.HasIndex(e => e.MonitorKey).IsUnique();
            entity.HasIndex(e => new { e.UserId, e.Symbol, e.CurrentState });
            entity.HasIndex(e => new { e.UserId, e.EpisodeKey });
        });

        modelBuilder.Entity<TradingDecisionMonitorEvent>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.Property(e => e.EventKey).IsRequired().HasMaxLength(64);
            entity.Property(e => e.IdempotencyKey).IsRequired().HasMaxLength(64);
            entity.Property(e => e.UserId).IsRequired().HasMaxLength(450);
            entity.Property(e => e.Symbol).IsRequired().HasMaxLength(20);
            entity.Property(e => e.CompanyName).IsRequired().HasMaxLength(200);
            entity.Property(e => e.Exchange).IsRequired().HasMaxLength(20);
            entity.Property(e => e.Currency).IsRequired().HasMaxLength(3);
            entity.Property(e => e.SourceType).IsRequired().HasMaxLength(20);
            entity.Property(e => e.LevelKey).IsRequired().HasMaxLength(120);
            entity.Property(e => e.LevelKind).IsRequired().HasMaxLength(40);
            entity.Property(e => e.Classification).IsRequired().HasMaxLength(30);
            entity.Property(e => e.Label).IsRequired().HasMaxLength(120);
            entity.Property(e => e.LowerPrice).HasPrecision(18, 4);
            entity.Property(e => e.UpperPrice).HasPrecision(18, 4);
            entity.Property(e => e.AnchorPrice).HasPrecision(18, 4);
            entity.Property(e => e.Atr).HasPrecision(18, 4);
            entity.Property(e => e.ObservedPrice).HasPrecision(18, 4);
            entity.Property(e => e.PriceBasis).IsRequired().HasMaxLength(30);
            entity.Property(e => e.TriggerDirection).IsRequired().HasMaxLength(10);
            entity.Property(e => e.PolicyVersion).IsRequired().HasMaxLength(80);
            entity.Property(e => e.EpisodeKey).IsRequired().HasMaxLength(120);
            entity.Property(e => e.PreviousState).IsRequired().HasMaxLength(30);
            entity.Property(e => e.CurrentState).IsRequired().HasMaxLength(30);
            entity.Property(e => e.EventType).IsRequired().HasMaxLength(40);
            entity.Property(e => e.Severity).IsRequired().HasMaxLength(20);
            entity.Property(e => e.ObservedReason).IsRequired().HasMaxLength(500);
            entity.Property(e => e.ReasonsJson).IsRequired();
            entity.Property(e => e.ApplicationFinalAction).HasMaxLength(160);
            entity.Property(e => e.ApplicationFinalActionId).HasMaxLength(80);
            entity.Property(e => e.ManualIntent).HasMaxLength(20);
            entity.Property(e => e.ManualAction).HasMaxLength(120);
            entity.Property(e => e.ManualNextCondition).HasMaxLength(500);
            entity.Property(e => e.ManualNotes).HasMaxLength(2000);
            entity.HasIndex(e => e.EventKey).IsUnique();
            entity.HasIndex(e => e.IdempotencyKey).IsUnique();
            entity.HasIndex(e => new { e.UserId, e.Symbol, e.CreatedAtUtc }).IsDescending(false, false, true);
            entity.HasIndex(e => new { e.UserId, e.EpisodeKey });
        });

        modelBuilder.Entity<TradingDecisionMonitorRun>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.Property(e => e.UserId).IsRequired().HasMaxLength(450);
            entity.Property(e => e.Status).IsRequired().HasMaxLength(30);
            entity.Property(e => e.Detail).HasMaxLength(1000);
            entity.HasIndex(e => new { e.UserId, e.TradingDate, e.StartedAtUtc })
                .IsDescending(false, false, true);
        });

        modelBuilder.Entity<TradingDecisionNotificationDelivery>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.Property(e => e.DeliveryKey).IsRequired().HasMaxLength(64);
            entity.Property(e => e.Mode).IsRequired().HasMaxLength(10);
            entity.Property(e => e.EventType).IsRequired().HasMaxLength(40);
            entity.Property(e => e.Severity).IsRequired().HasMaxLength(20);
            entity.Property(e => e.Status).IsRequired().HasMaxLength(20);
            entity.Property(e => e.Subject).IsRequired().HasMaxLength(200);
            entity.Property(e => e.PreviewHtml).IsRequired();
            entity.Property(e => e.BodyHash).IsRequired().HasMaxLength(64);
            entity.Property(e => e.ProviderMessageId).HasMaxLength(200);
            entity.Property(e => e.CoveredBySwingAlert).HasMaxLength(200);
            entity.Property(e => e.LastError).HasMaxLength(1000);
            entity.Property(e => e.RowVersion).IsRowVersion();
            entity.HasIndex(e => e.DeliveryKey).IsUnique();
            entity.HasIndex(e => new { e.Status, e.NextAttemptAtUtc });
            entity.HasIndex(e => e.EventId);
            entity.HasOne(e => e.Event)
                .WithMany()
                .HasForeignKey(e => e.EventId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<MarketLeadershipTracker>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.Property(e => e.UserId).IsRequired().HasMaxLength(450);
            entity.Property(e => e.Symbol).IsRequired().HasMaxLength(20);
            entity.Property(e => e.DisplayName).IsRequired().HasMaxLength(200);
            entity.Property(e => e.TrackerType).HasConversion<string>().HasMaxLength(20);
            entity.HasIndex(e => new { e.UserId, e.Symbol }).IsUnique().HasFilter("[IsActive] = 1");
        });

        modelBuilder.Entity<PortfolioSnapshot>(entity =>
        {
            entity.HasKey(e => e.UserId);
            entity.Property(e => e.UserId).IsRequired().HasMaxLength(450);
            entity.Property(e => e.SnapshotJson).IsRequired().HasDefaultValue("[]");
        });

        modelBuilder.Entity<WatchlistSnapshot>(entity =>
        {
            entity.HasKey(e => e.UserId);
            entity.Property(e => e.UserId).IsRequired().HasMaxLength(450);
            entity.Property(e => e.SnapshotJson).IsRequired().HasDefaultValue("[]");
        });

        modelBuilder.Entity<DashboardSnapshot>(entity =>
        {
            entity.HasKey(e => e.UserId);
            entity.Property(e => e.UserId).IsRequired().HasMaxLength(450);
            entity.Property(e => e.SnapshotJson).IsRequired().HasDefaultValue("{}");
        });

        modelBuilder.Entity<TransactionContextSnapshot>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.Property(e => e.TrendShiftAtEntry).HasMaxLength(50);
            entity.Property(e => e.FibZoneAtEntry).HasMaxLength(30);
            entity.Property(e => e.VolumeSignalAtEntry).HasMaxLength(30);
            entity.Property(e => e.TurnStrengthAtEntry).HasMaxLength(20);
            entity.Property(e => e.ValueTierAtEntry).HasMaxLength(30);
            entity.Property(e => e.HoldingRoleAtEntry).HasMaxLength(20);
            entity.Property(e => e.SectorAllocationStatusAtEntry).HasMaxLength(20);
            entity.Property(e => e.RsiAtEntry).HasColumnType("decimal(7,4)");
            entity.Property(e => e.ValueScoreAtEntry).HasColumnType("decimal(7,2)");
            entity.HasIndex(e => e.TransactionId);
        });

        modelBuilder.Entity<TransactionFinalActionSnapshot>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.Property(e => e.UserId).HasMaxLength(450);
            entity.Property(e => e.Symbol).IsRequired().HasMaxLength(30);
            entity.Property(e => e.AccountType).HasMaxLength(100);
            entity.Property(e => e.RoleAtTrade).HasMaxLength(30);
            entity.Property(e => e.CaptureMethod).IsRequired().HasMaxLength(20);
            entity.Property(e => e.RuleVersion).IsRequired().HasMaxLength(20);
            entity.Property(e => e.Status).IsRequired().HasMaxLength(12);
            entity.Property(e => e.UnavailableReason).HasMaxLength(40);
            entity.Property(e => e.FinalActionId).HasMaxLength(80);
            entity.Property(e => e.FinalActionLabel).HasMaxLength(120);
            entity.Property(e => e.SourceOrigin).HasMaxLength(30);
            entity.HasIndex(e => e.TransactionId).IsUnique().HasDatabaseName("UX_TransactionFinalActionSnapshots_TransactionId");
        });

        modelBuilder.Entity<AutomationRunLog>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.Property(e => e.TradingDate).IsRequired().HasMaxLength(10);
            entity.Property(e => e.TriggerType).IsRequired().HasMaxLength(20);
            entity.Property(e => e.TriggerCorrelationId).HasMaxLength(32);
            entity.Property(e => e.OverallStatus).IsRequired().HasMaxLength(30).HasDefaultValue("Running");
            entity.Property(e => e.OwnerUserId).IsRequired().HasMaxLength(450);
            entity.Property(e => e.RefreshStatus).HasMaxLength(20).HasDefaultValue("");
            entity.Property(e => e.RsiStatus).HasMaxLength(20).HasDefaultValue("");
            entity.Property(e => e.SnapshotStatus).HasMaxLength(20).HasDefaultValue("");
            entity.Property(e => e.SnapshotSource).HasMaxLength(30);
            entity.Property(e => e.ValueScreenerStatus).HasMaxLength(20).HasDefaultValue("");
            entity.Property(e => e.LastHeartbeatStep).HasMaxLength(100);
            entity.Property(e => e.ErrorStep).HasMaxLength(100);
            entity.Property(e => e.ErrorMessage).HasMaxLength(2000);
            entity.Property(e => e.MachineName).HasMaxLength(100).HasDefaultValue("");
            entity.HasIndex(e => e.RunId).IsUnique();
            entity.HasIndex(e => e.TradingDate);
            entity.HasIndex(e => e.TriggerCorrelationId);
        });

        modelBuilder.Entity<AutomationNotificationRecord>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.Property(e => e.OperationKey).IsRequired().HasMaxLength(100);
            entity.Property(e => e.Action).IsRequired().HasMaxLength(40);
            entity.Property(e => e.Status).IsRequired().HasMaxLength(20);
            entity.Property(e => e.ErrorMessage).HasMaxLength(1000);
            entity.HasIndex(e => e.OperationKey).IsUnique();
        });

        modelBuilder.Entity<AuditLog>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.Property(e => e.OccurredAtUtc).HasColumnType("datetime2(3)");
            entity.Property(e => e.UserId).HasMaxLength(450);
            entity.Property(e => e.UserName).HasMaxLength(256);
            entity.Property(e => e.Source).IsRequired().HasMaxLength(20);
            entity.Property(e => e.Category).IsRequired().HasMaxLength(20);
            entity.Property(e => e.Action).IsRequired().HasMaxLength(20);
            entity.Property(e => e.EntityType).IsRequired().HasMaxLength(60);
            entity.Property(e => e.EntityId).HasMaxLength(64);
            entity.Property(e => e.Symbol).HasMaxLength(30);
            entity.Property(e => e.AccountType).HasMaxLength(120);
            entity.Property(e => e.Summary).IsRequired().HasMaxLength(500);
            entity.Property(e => e.CorrelationId).HasMaxLength(64);
            entity.HasIndex(e => e.OccurredAtUtc).IsDescending();
            entity.HasIndex(e => new { e.UserId, e.OccurredAtUtc }).IsDescending(false, true);
            entity.HasIndex(e => new { e.Category, e.OccurredAtUtc }).IsDescending(false, true);
            entity.HasIndex(e => new { e.Symbol, e.OccurredAtUtc }).IsDescending(false, true);
        });

        modelBuilder.Entity<SignalAuditEvent>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.Property(e => e.UserId).IsRequired().HasMaxLength(450);
            entity.Property(e => e.Symbol).IsRequired().HasMaxLength(30);
            entity.Property(e => e.AnalysisSymbol).IsRequired().HasMaxLength(30);
            entity.Property(e => e.Currency).HasMaxLength(10);
            entity.Property(e => e.SignalType).IsRequired().HasMaxLength(60);
            entity.Property(e => e.SignalCategory).IsRequired().HasMaxLength(20);
            entity.Property(e => e.Direction).IsRequired().HasMaxLength(10);
            entity.Property(e => e.SignalDate).HasColumnType("date");
            entity.Property(e => e.EpisodeEndedDate).HasColumnType("date");
            entity.Property(e => e.CapturedAtUtc).HasColumnType("datetime2(3)");
            entity.Property(e => e.MyActionUpdatedUtc).HasColumnType("datetime2(3)");
            entity.Property(e => e.SignalPrice).HasColumnType("decimal(18,6)");
            entity.Property(e => e.Score).HasColumnType("decimal(9,2)");
            entity.Property(e => e.Role).HasMaxLength(30);
            entity.Property(e => e.Source).IsRequired().HasMaxLength(20);
            entity.Property(e => e.Origin).IsRequired().HasMaxLength(20);
            entity.Property(e => e.RuleVersion).HasMaxLength(40);
            entity.Property(e => e.EpisodeKey).IsRequired().HasMaxLength(120);
            entity.Property(e => e.MyAction).IsRequired().HasMaxLength(20);
            entity.Property(e => e.MyActionNote).HasMaxLength(1000);
            entity.Property(e => e.EligibilityStatus).IsRequired().HasMaxLength(20).HasDefaultValue(SignalEligibility.Unverified);
            entity.Property(e => e.BasisClose).HasColumnType("decimal(18,6)");
            // Idempotency: one row per deterministic episode, even under concurrent EOD runs.
            entity.HasIndex(e => new { e.UserId, e.EpisodeKey }).IsUnique();
            entity.HasIndex(e => new { e.UserId, e.SignalDate }).IsDescending(false, true);
            entity.HasIndex(e => new { e.UserId, e.Symbol, e.SignalType });
            entity.Property(e => e.Status).IsRequired().HasMaxLength(20).HasDefaultValue(SignalStatuses.Active);
            entity.Property(e => e.StatusReason).HasMaxLength(200);
            entity.Property(e => e.StatusChangedAtUtc).HasColumnType("datetime2(3)");
            entity.Property(e => e.LastValidatedAtUtc).HasColumnType("datetime2(3)");
            entity.Property(e => e.PerformanceAudited).HasDefaultValue(true);
            entity.HasOne(e => e.SupersededBy).WithMany().HasForeignKey(e => e.SupersededByEventId).OnDelete(DeleteBehavior.NoAction);
            // At most one open episode per recommendation identity, even under concurrent runs.
            entity.HasIndex(e => new { e.UserId, e.Symbol, e.SignalType, e.Source }).IsUnique()
                .HasFilter("[EpisodeEndedDate] IS NULL").HasDatabaseName("UX_SignalAuditEvents_OpenIdentity");
            entity.HasIndex(e => new { e.UserId, e.Status });
            entity.Property(e => e.RecordKind).HasMaxLength(20);
            entity.Property(e => e.ConfirmedSessionDate).HasColumnType("date");
            entity.HasIndex(e => new { e.UserId, e.RecordKind, e.Status }).HasDatabaseName("IX_SignalAuditEvents_UserId_RecordKind_Status");
        });

        modelBuilder.Entity<TechnicalStatusHistory>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.Property(e => e.UserId).IsRequired().HasMaxLength(450);
            entity.Property(e => e.Symbol).IsRequired().HasMaxLength(30);
            entity.Property(e => e.AnalysisSymbol).IsRequired().HasMaxLength(30);
            entity.Property(e => e.SessionDate).HasColumnType("date");
            entity.Property(e => e.Status).IsRequired().HasMaxLength(30);
            entity.Property(e => e.Price).HasColumnType("decimal(18,6)");
            entity.Property(e => e.Reason).HasMaxLength(500);
            entity.Property(e => e.CapturedAtUtc).HasColumnType("datetime2(3)");
            // Deterministic identity: one observation per user, normalized symbol and completed session.
            entity.HasIndex(e => new { e.UserId, e.Symbol, e.SessionDate }).IsUnique()
                .HasDatabaseName("UX_TechnicalStatusHistory_UserSymbolSession");
        });

        modelBuilder.Entity<PortfolioItem>(entity =>
        {
            entity.HasIndex(e => e.TradeEpisodeId).HasDatabaseName("IX_PortfolioItems_TradeEpisodeId");
        });

        modelBuilder.Entity<TradeEpisode>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.Property(e => e.UserId).HasMaxLength(450);
            entity.Property(e => e.AccountType).IsRequired().HasMaxLength(120);
            entity.Property(e => e.Symbol).IsRequired().HasMaxLength(20);
            entity.Property(e => e.Status).IsRequired().HasMaxLength(10);
            entity.Property(e => e.Source).IsRequired().HasMaxLength(20);
            entity.HasIndex(e => new { e.AccountType, e.Symbol, e.Status });
        });

        modelBuilder.Entity<RiskPlan>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.Property(e => e.UserId).HasMaxLength(450);
            entity.Property(e => e.AccountType).IsRequired().HasMaxLength(120);
            entity.Property(e => e.Symbol).IsRequired().HasMaxLength(20);
            entity.Property(e => e.PlannedStopPrice).HasColumnType("decimal(18,4)");
            entity.Property(e => e.TargetPrice).HasColumnType("decimal(18,4)");
            entity.Property(e => e.StopType).IsRequired().HasMaxLength(10);
            entity.Property(e => e.StopRationale).HasMaxLength(1000);
            entity.Property(e => e.TradeRationale).HasMaxLength(1000);
            entity.Property(e => e.RiskNotes).HasMaxLength(2000);
            entity.Property(e => e.Currency).HasMaxLength(3);
            entity.Property(e => e.RowVersion).IsRowVersion();
            entity.HasIndex(e => new { e.UserId, e.AccountType, e.Symbol, e.TradeEpisodeId })
                .IsUnique().HasFilter(null);
        });

        modelBuilder.Entity<BrokerStopRecord>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.Property(e => e.ImportKey).HasMaxLength(200);
            entity.Property(e => e.UserId).HasMaxLength(450);
            entity.Property(e => e.AccountType).IsRequired().HasMaxLength(120);
            entity.Property(e => e.Symbol).IsRequired().HasMaxLength(20);
            entity.Property(e => e.OrderType).IsRequired().HasMaxLength(20);
            entity.Property(e => e.TriggerPrice).HasColumnType("decimal(18,4)");
            entity.Property(e => e.LimitPrice).HasColumnType("decimal(18,4)");
            entity.Property(e => e.Currency).IsRequired().HasMaxLength(3);
            entity.Property(e => e.UserStatus).IsRequired().HasMaxLength(30);
            entity.Property(e => e.BrokerVerificationStatus).IsRequired().HasMaxLength(20);
            entity.Property(e => e.CoveredQuantity).HasColumnType("decimal(18,6)");
            entity.Property(e => e.BrokerOrderRef).HasMaxLength(100);
            entity.Property(e => e.ConfirmationSource).IsRequired().HasMaxLength(30);
            entity.Property(e => e.Notes).HasMaxLength(1000);
            entity.Property(e => e.RowVersion).IsRowVersion();
            entity.HasIndex(e => e.OrderIdentity).IsUnique();
            entity.HasIndex(e => e.ImportKey).IsUnique().HasFilter("[ImportKey] IS NOT NULL")
                .HasDatabaseName("UX_BrokerStopRecords_ImportKey");
            entity.HasIndex(e => new { e.AccountType, e.Symbol, e.UserStatus });
        });

        modelBuilder.Entity<SwingPriceAlert>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.Property(e => e.OwnerUserId).IsRequired().HasMaxLength(450);
            entity.Property(e => e.Account).IsRequired().HasMaxLength(120);
            entity.Property(e => e.Symbol).IsRequired().HasMaxLength(20);
            entity.Property(e => e.Kind).IsRequired().HasMaxLength(10);
            entity.Property(e => e.LevelSource).IsRequired().HasMaxLength(10);
            entity.Property(e => e.LevelPrice).HasColumnType("decimal(18,4)");
            entity.Property(e => e.TriggerObservedPrice).HasColumnType("decimal(18,4)");
            entity.Property(e => e.Currency).IsRequired().HasMaxLength(3);
            entity.Property(e => e.IdempotencyKey).IsRequired().HasMaxLength(300);
            entity.Property(e => e.SessionDate).HasColumnType("date");
            entity.Property(e => e.EodReminderSession).HasColumnType("date");
            entity.Property(e => e.DeliveryState).IsRequired().HasMaxLength(20);
            entity.Property(e => e.Status).IsRequired().HasMaxLength(10);
            entity.Property(e => e.ResolutionReason).HasMaxLength(20);
            entity.Property(e => e.EodReminderState).HasMaxLength(20);
            entity.Property(e => e.LastError).HasMaxLength(500);
            entity.HasIndex(e => e.IdempotencyKey).IsUnique();
            entity.HasIndex(e => new { e.OwnerUserId, e.Status });
        });

        modelBuilder.Entity<SwingQuoteObservation>(entity =>
        {
            entity.HasKey(e => e.Symbol);
            entity.Property(e => e.Symbol).HasMaxLength(20);
        });

        modelBuilder.Entity<SwingAlertCheckRun>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.Property(e => e.TradingDate).IsRequired().HasMaxLength(10);
            entity.Property(e => e.Status).IsRequired().HasMaxLength(20);
            entity.Property(e => e.Detail).HasMaxLength(500);
            entity.HasIndex(e => new { e.TradingDate, e.StartedAtUtc });
        });

        modelBuilder.Entity<RiskAuditEvent>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.Property(e => e.UserId).HasMaxLength(450);
            entity.Property(e => e.UserName).HasMaxLength(256);
            entity.Property(e => e.Source).IsRequired().HasMaxLength(10);
            entity.Property(e => e.Symbol).IsRequired().HasMaxLength(20);
            entity.Property(e => e.AccountType).IsRequired().HasMaxLength(120);
            entity.Property(e => e.EventType).IsRequired().HasMaxLength(40);
            entity.Property(e => e.Reason).HasMaxLength(1000);
            entity.Property(e => e.CorrelationId).HasMaxLength(64);
            entity.HasOne(e => e.RiskPlan).WithMany().HasForeignKey(e => e.RiskPlanId).OnDelete(DeleteBehavior.NoAction);
            entity.HasOne(e => e.BrokerStopRecord).WithMany().HasForeignKey(e => e.BrokerStopRecordId).OnDelete(DeleteBehavior.NoAction);
            entity.HasIndex(e => new { e.AccountType, e.Symbol, e.OccurredAtUtc });
            entity.HasIndex(e => new { e.UserId, e.TradeEpisodeId, e.OccurredAtUtc });
        });

        // PM-029 Trading Opportunities
        modelBuilder.Entity<IndexConstituent>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.Property(e => e.IndexCode).IsRequired().HasMaxLength(20);
            entity.Property(e => e.Symbol).IsRequired().HasMaxLength(20);
            entity.Property(e => e.CompanyName).IsRequired().HasMaxLength(200);
            entity.Property(e => e.EffectiveFrom).HasColumnType("date");
            entity.Property(e => e.EffectiveTo).HasColumnType("date");
            entity.Property(e => e.Source).IsRequired().HasMaxLength(300);
            entity.Property(e => e.SourceAsOfDate).HasColumnType("date");
            entity.Property(e => e.VerifiedBy).HasMaxLength(256);
            entity.HasIndex(e => new { e.IndexCode, e.Symbol, e.EffectiveFrom }).IsUnique();
        });
        modelBuilder.Entity<SectorBenchmarkMapping>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Sector).IsRequired().HasMaxLength(100);
            entity.Property(e => e.Market).IsRequired().HasMaxLength(10);
            entity.Property(e => e.BenchmarkSymbol).IsRequired().HasMaxLength(20);
            entity.Property(e => e.BenchmarkName).IsRequired().HasMaxLength(200);
            entity.Property(e => e.Currency).IsRequired().HasMaxLength(3);
            entity.Property(e => e.ProviderSectorAliasesJson).IsRequired().HasDefaultValue("[]");
            entity.Property(e => e.Notes).HasMaxLength(500);
            entity.Property(e => e.Source).HasMaxLength(300);
            entity.Property(e => e.SourceAsOfDate).HasColumnType("date");
            entity.Property(e => e.UpdatedBy).HasMaxLength(256);
            entity.HasIndex(e => new { e.Sector, e.Market }).IsUnique().HasFilter("[IsActive] = 1");
        });
        modelBuilder.Entity<OpportunitySnapshot>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.Property(e => e.UserId).IsRequired().HasMaxLength(450);
            entity.Property(e => e.ScoringVersion).IsRequired().HasMaxLength(20);
            entity.Property(e => e.EvaluationId).HasMaxLength(64);
            entity.Property(e => e.DataAsOfSession).HasColumnType("date");
            entity.Property(e => e.Status).IsRequired().HasMaxLength(20);
            entity.Property(e => e.ErrorSummary).HasMaxLength(1000);
            entity.Property(e => e.SnapshotJson).IsRequired();
            entity.HasIndex(e => new { e.UserId, e.ComputedAtUtc });
        });
        modelBuilder.Entity<OpportunityRefreshState>(entity =>
        {
            entity.HasKey(e => e.UserId);
            entity.Property(e => e.UserId).HasMaxLength(450);
            entity.Property(e => e.LastAttemptStatus).HasMaxLength(20);
            entity.Property(e => e.ErrorSummary).HasMaxLength(1000);
        });
        modelBuilder.Entity<SymbolDataIssue>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.Property(e => e.UserId).IsRequired().HasMaxLength(450);
            entity.Property(e => e.Symbol).IsRequired().HasMaxLength(32);
            entity.Property(e => e.Source).IsRequired().HasMaxLength(40);
            entity.Property(e => e.Reason).IsRequired().HasMaxLength(500);
            entity.Property(e => e.TradingDate).HasMaxLength(10);
            entity.HasIndex(e => new { e.UserId, e.Symbol, e.Source }).IsUnique();
        });
        // SQL Server datetime2 has no timezone marker. Timestamp properties in this app are written
        // with DateTime.UtcNow; stamp Kind=Utc on read so JSON emits a trailing "Z" for Angular.
        var utcConverter = new Microsoft.EntityFrameworkCore.Storage.ValueConversion.ValueConverter<DateTime, DateTime>(
            v => v, v => DateTime.SpecifyKind(v, DateTimeKind.Utc));
        var nullableUtcConverter = new Microsoft.EntityFrameworkCore.Storage.ValueConversion.ValueConverter<DateTime?, DateTime?>(
            v => v, v => v.HasValue ? DateTime.SpecifyKind(v.Value, DateTimeKind.Utc) : v);

        foreach (var entityType in modelBuilder.Model.GetEntityTypes())
        {
            foreach (var property in entityType.GetProperties())
            {
                if (!property.Name.EndsWith("Utc", StringComparison.Ordinal) &&
                    !property.Name.EndsWith("At", StringComparison.Ordinal)) continue;
                if (property.ClrType == typeof(DateTime)) property.SetValueConverter(utcConverter);
                else if (property.ClrType == typeof(DateTime?)) property.SetValueConverter(nullableUtcConverter);
            }
        }
    }
}

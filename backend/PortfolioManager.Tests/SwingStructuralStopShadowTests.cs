using System.Text;
using System.Text.Json;
using PortfolioManager.Api.Models;
using PortfolioManager.Api.Services;
using PortfolioManager.Api.Services.Opportunities;

namespace PortfolioManager.Tests;

/// <summary>
/// Shadow comparison of the production Swing stop policy against pm029-swing-structural-stop-v1 on identical stored inputs. It is opt-in:
/// set PM029_SHADOW_SNAPSHOTS to a folder of exported OpportunitySnapshots.SnapshotJson files (snap*.json) and PM029_SHADOW_OUT to the report path.
/// It reads files only; nothing is written to the database. Inputs are the stored scan facts and confirmed structure of each session, so no
/// later bar can influence an earlier evaluation.
/// </summary>
public sealed class SwingStructuralStopShadowTests
{
    private static readonly string[] SetupReasons =
        ["NoValidStop", "DynamicStopMissing", "StopAtOrAboveEntry", "StopOutsideVolatilityBand", "NoStructuralTarget", "MarketSetupUnavailable",
         OpportunityReasons.StructuralStopUnavailable];

    private sealed record Outcome(string Symbol, DateOnly Session, decimal? Rsi, string LegacyKind, string PolicyKind,
        string? Source, string LegacyQuality, string PolicyQuality, decimal? MarketR, decimal? ConservativeR,
        decimal? StopAtr, decimal? RiskPct, decimal? RawLevelAtr, decimal? RawLevelRiskPct, string Reasons, bool LegacyHadStop, bool LegacyEqual, bool TargetPartial);

    [Fact]
    public void ShadowComparison_OnStoredSnapshots()
    {
        var folder = Environment.GetEnvironmentVariable("PM029_SHADOW_SNAPSHOTS");
        var output = Environment.GetEnvironmentVariable("PM029_SHADOW_OUT");
        if (string.IsNullOrWhiteSpace(folder) || string.IsNullOrWhiteSpace(output) || !Directory.Exists(folder)) return;

        var report = new StringBuilder();
        var all = new List<(string File, DateOnly Session, DateTime ComputedAt, List<Outcome> Rows)>();
        foreach (var file in Directory.GetFiles(folder, "snap*.json").OrderBy(f => f, StringComparer.Ordinal))
        {
            var payload = JsonSerializer.Deserialize<OpportunitySnapshotPayload>(File.ReadAllText(file), OpportunityService.Json)!;
            var rows = new List<Outcome>();
            DateOnly session = default;
            foreach (var record in payload.Records.Where(r => r.Row.RowStatus == "Ok"))
            {
                var row = record.Row;
                session = row.Freshness.ExpectedSession;
                var ind = row.Indicators;
                if (ind.Price is not > 0m || row.SetupQuality is null) continue;
                var scannedAt = DateTime.SpecifyKind(row.Freshness.ScannedAtUtc ?? DateTime.UtcNow, DateTimeKind.Utc);
                var scan = new RsiScanResult
                {
                    Symbol = row.Symbol, AnalysisTicker = row.AnalysisTicker ?? row.Symbol, AnalysisMarket = row.Exchange,
                    AnalysisCurrency = row.Currency ?? "", TradingDate = row.Freshness.ExpectedSession, ScannedAt = scannedAt,
                    CurrentPrice = ind.Price.Value, DailyAtr = ind.Atr ?? 0m, DynamicStopLoss = ind.DynamicStopLoss ?? 0m,
                    Week52High = ind.Week52High ?? 0m, ChannelDirection = "NONE",
                };
                var stored = row.SetupQuality;
                var structureReasons = stored.ReasonCodes.Where(c => !SetupReasons.Contains(c) && c != "SetupPolicyApprovalRequired").ToList();
                var structure = new SetupQualityCalculator.ConfirmedStructure(structureReasons, stored.Support, stored.SupportSession,
                    stored.Resistance, stored.ResistanceSession);

                var legacy = TradeSetupResolver.Resolve(scan, scan.TradingDate);
                var evidence = new StructuralStopEvidence(structure.Support, structure.SupportSession, scan.AnalysisCurrency);
                var policy = TradeSetupResolver.Resolve(scan, scan.TradingDate, evidence);
                var legacyQuality = SetupQualityCalculator.Evaluate(scan, null, scan.TradingDate, scannedAt, true, false, structure);
                var policyQuality = SetupQualityCalculator.Evaluate(scan, null, scan.TradingDate, scannedAt, true, true, structure);

                decimal? rawAtr = null, rawRisk = null;
                if (structure.Support is { } level && level > 0m && level < scan.CurrentPrice && scan.DailyAtr > 0m && scan.DynamicStopLoss <= 0m)
                {
                    rawAtr = (scan.CurrentPrice - level) / scan.DailyAtr;
                    rawRisk = (scan.CurrentPrice - level) / scan.CurrentPrice * 100m;
                }
                // Existing RSI setups: identical in every calculated field; the stored setup validates that the reconstructed scan reproduces production.
                var legacyEqual = legacy.Kind == policy.Kind && legacy.Stop == policy.Stop && legacy.Target == policy.Target
                    && legacy.RewardRisk == policy.RewardRisk && legacy.StopDistanceAtr == policy.StopDistanceAtr
                    && legacy.ReasonCodes.SequenceEqual(policy.ReasonCodes);
                rows.Add(new Outcome(row.Symbol, session, ind.Rsi14, legacy.Kind.ToString(), policy.Kind.ToString(), policy.StopSource,
                    legacyQuality.Status, policyQuality.Status, policy.RewardRisk, policyQuality.ConservativeRewardRisk,
                    policy.StopDistanceAtr, policy.RiskPct, rawAtr, rawRisk, string.Join(";", policy.ReasonCodes),
                    scan.DynamicStopLoss > 0m, legacyEqual, !string.Equals(ind.ChannelState, "NONE", StringComparison.OrdinalIgnoreCase)));
            }
            all.Add((Path.GetFileName(file), session, default, rows));
        }

        report.AppendLine("# Swing structural stop - shadow comparison");
        report.AppendLine();
        report.AppendLine("Inputs: stored OpportunitySnapshots (scan facts, confirmed support/resistance already computed from verified history at each session). Policy: " + SwingStopSources.PolicyVersion + ".");
        report.AppendLine("Limitation: stored snapshots do not keep the upper channel rail or open-gap level, so the structural target is the 52-week high only; Market R is therefore an upper bound where a nearer rail/gap would exist (rows with a channel state are counted as 'target partial').");
        report.AppendLine();
        foreach (var (file, session, _, rows) in all)
        {
            Section(report, $"{file} (session {session:yyyy-MM-dd})", rows);
        }
        var distinct = all.GroupBy(a => a.Session).Select(g => g.Last()).ToList();
        Section(report, $"Pooled distinct sessions ({distinct.Count}: {string.Join(", ", distinct.Select(d => d.Session.ToString("yyyy-MM-dd")))})", distinct.SelectMany(d => d.Rows).ToList());
        Directory.CreateDirectory(Path.GetDirectoryName(output)!);
        File.WriteAllText(output, report.ToString());

        Assert.All(all.SelectMany(a => a.Rows).Where(r => r.LegacyHadStop), r => Assert.True(r.LegacyEqual, $"{r.Symbol} {r.Session}: an existing RSI setup changed"));
        Assert.All(all.SelectMany(a => a.Rows), r => Assert.True(r.PolicyKind != "Unavailable" || r.MarketR is null));
    }

    private static void Section(StringBuilder sb, string title, List<Outcome> rows)
    {
        sb.AppendLine($"## {title}");
        sb.AppendLine();
        sb.AppendLine($"- Evaluated candidates (scan available): {rows.Count}");
        int Valid(Func<Outcome, string> kind) => rows.Count(r => kind(r) is "ValidCandidate" or "NotActionable");
        sb.AppendLine($"- Setup coverage (valid or not actionable): before {Valid(r => r.LegacyKind)} -> after {Valid(r => r.PolicyKind)}");
        sb.AppendLine($"- Stop source: " + string.Join(", ", rows.GroupBy(r => r.Source ?? "(none)").OrderBy(g => g.Key).Select(g => $"{g.Key}={g.Count()}")));
        sb.AppendLine($"- Setup Quality before: " + Dist(rows.Select(r => r.LegacyQuality)));
        sb.AppendLine($"- Setup Quality after: " + Dist(rows.Select(r => r.PolicyQuality)));
        var structural = rows.Where(r => r.Source == SwingStopSources.StructuralSwingLow).ToList();
        sb.AppendLine($"- New structural-stop setups: {structural.Count} (Market R median {Median(structural.Select(r => r.MarketR))}, Conservative R median {Median(structural.Select(r => r.ConservativeR))}, stop ATR median {Median(structural.Select(r => r.StopAtr))}, risk % median {Median(structural.Select(r => r.RiskPct))})");
        var candidates = rows.Where(r => r.RawLevelAtr is not null).ToList();
        sb.AppendLine($"- Raw confirmed swing lows evaluated (no staged stop): {candidates.Count}; below 0.5 ATR: {candidates.Count(r => r.RawLevelAtr < 0.5m)}; above 4 ATR: {candidates.Count(r => r.RawLevelAtr > 4m)}; above 15% risk: {candidates.Count(r => r.RawLevelRiskPct > 15m)}");
        sb.AppendLine($"- Rejection reasons after: " + string.Join(", ", rows.Where(r => r.PolicyKind == "Unavailable").SelectMany(r => r.Reasons.Split(';', StringSplitOptions.RemoveEmptyEntries)).GroupBy(x => x).OrderByDescending(g => g.Count()).Select(g => $"{g.Key}={g.Count()}")));
        sb.AppendLine($"- Existing RSI setups: {rows.Count(r => r.LegacyHadStop)}; identical after: {rows.Count(r => r.LegacyHadStop && r.LegacyEqual)}");
        sb.AppendLine($"- New structural setups where target evidence is partial (channel state present): {structural.Count(r => r.TargetPartial)}");
        sb.AppendLine();
        foreach (var s in new[] { "AVGO", "WDC", "ROL" })
            foreach (var r in rows.Where(r => r.Symbol == s))
                sb.AppendLine($"  - {s}: RSI {r.Rsi}, {r.LegacyKind}/{r.LegacyQuality} -> {r.PolicyKind}/{r.PolicyQuality}, source {r.Source ?? "(none)"}, stop {Fmt(r.StopAtr)} ATR, risk {Fmt(r.RiskPct)}%, Market R {Fmt(r.MarketR)}, Conservative R {Fmt(r.ConservativeR)}");
        sb.AppendLine();
    }

    private static string Fmt(decimal? v) => v is null ? "n/a" : Math.Round(v.Value, 2).ToString(System.Globalization.CultureInfo.InvariantCulture);
    private static string Dist(IEnumerable<string> values) => string.Join(", ", values.GroupBy(v => v).OrderBy(g => g.Key).Select(g => $"{g.Key}={g.Count()}"));
    private static string Median(IEnumerable<decimal?> values)
    {
        var list = values.Where(v => v is not null).Select(v => v!.Value).Order().ToList();
        return list.Count == 0 ? "n/a" : Fmt(list[list.Count / 2]);
    }
}

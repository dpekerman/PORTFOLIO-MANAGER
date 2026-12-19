using PortfolioManager.Api.Models;

namespace PortfolioManager.Api.Services.FinalAction;

/// <summary>
/// The single place where a provider/classified sector is matched to the portfolio's own allocation target names. Configured target
/// names are the canonical vocabulary: a label that is a synonym of a configured target (for example "Basic Materials" for "Materials")
/// is the same sector for every authoritative comparison (sector weights, sector gate, Portfolio Fit, Action Center, dashboard allocation).
/// It only translates names; thresholds and tolerances are untouched, and original sector labels stay stored as they were.
/// </summary>
public static class AllocationSectorEvidence
{
    public const string Unknown = "SectorUnknown";
    /// <summary>The name is neither a configured target nor a known sector name: it cannot be checked, so new capital needs review.</summary>
    public const string Unrecognized = "SectorTargetUnrecognized";
    /// <summary>A known sector with no configured target: informational only, never a restriction.</summary>
    public const string NoTarget = "SectorNoTarget";

    // Each group lists names that denote the same sector; the first one that exists as a configured target is canonical.
    private static readonly string[][] SynonymGroups =
    [
        ["Technology", "Information Technology", "Tech"],
        ["Healthcare", "Health Care"],
        ["Financial Services", "Financials"],
        ["Consumer Cyclical", "Consumer Discretionary"],
        ["Consumer Defensive", "Consumer Staples"],
        ["Communication Services", "Telecommunication Services", "Communication"],
        ["Materials", "Basic Materials"],
        ["Energy"],
        ["Industrials"],
        ["Utilities"],
        ["Real Estate"],
    ];

    // Funds and ETFs have no single-sector target; they are not a sector evidence failure.
    private static readonly HashSet<string> NotApplicable = new(StringComparer.OrdinalIgnoreCase) { "ETFs & Funds", "ETF", "Fund" };
    private static readonly HashSet<string> NotASector = new(StringComparer.OrdinalIgnoreCase) { "N/A", "Unknown" };

    private static bool Same(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The configured target name this sector label stands for, or the trimmed label itself when no configured target matches.
    /// Used both for the sector being proposed and for every existing holding, so equal labels always compare equal.
    /// </summary>
    public static string Canonical(string? sector, IReadOnlyList<AllocationSectorTarget> targets)
    {
        var name = sector?.Trim() ?? "";
        if (name.Length == 0) return "";
        if (targets.FirstOrDefault(t => Same(t.Sector, name)) is { } exact) return exact.Sector;
        var group = SynonymGroups.FirstOrDefault(g => g.Contains(name, StringComparer.OrdinalIgnoreCase));
        if (group is not null)
            foreach (var candidate in group)
                if (targets.FirstOrDefault(t => Same(t.Sector, candidate)) is { } match)
                    return match.Sector;
        return name;
    }

    /// <summary>True when both labels denote the same sector (same configured target, or the same label).</summary>
    public static bool SameSector(string? a, string? b, IReadOnlyList<AllocationSectorTarget> targets) =>
        Same(Canonical(a, targets), Canonical(b, targets));

    /// <returns>The sector name to measure (the matching target's own name when one exists) and the evidence gap, if any.</returns>
    public static (string Sector, string? Gap) ForNewPosition(string? sector, IReadOnlyList<AllocationSectorTarget> targets)
    {
        var name = sector?.Trim() ?? "";
        // No sector allocation policy configured: there is nothing to check a new position against.
        if (targets.Count == 0) return (name, null);
        if (name.Length == 0 || NotASector.Contains(name)) return ("", Unknown);
        if (NotApplicable.Contains(name)) return (name, null);

        var canonical = Canonical(name, targets);
        if (targets.Any(t => Same(t.Sector, canonical))) return (canonical, null);

        // Recognized sector without a configured target: no restriction is invented for it.
        return SynonymGroups.Any(g => g.Contains(name, StringComparer.OrdinalIgnoreCase)) ? (name, NoTarget) : (name, Unrecognized);
    }
}

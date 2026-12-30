namespace PortfolioManager.Api.Models;

public sealed class TradingDecisionTechnicalSnapshot
{
    public long Id { get; set; }
    public string UserId { get; set; } = string.Empty;
    public string Symbol { get; set; } = string.Empty;
    public string? AnalysisSymbol { get; set; }
    public string? AnalysisMarket { get; set; }
    public string? AnalysisCurrency { get; set; }
    public DateOnly EvidenceSession { get; set; }
    public DateTime ComputedAtUtc { get; set; } = DateTime.UtcNow;
    public string Status { get; set; } = string.Empty;
    public string EvidenceVersion { get; set; } = string.Empty;
    public string InputHash { get; set; } = string.Empty;
    public string SnapshotJson { get; set; } = "[]";
    public string? ErrorSummary { get; set; }
}

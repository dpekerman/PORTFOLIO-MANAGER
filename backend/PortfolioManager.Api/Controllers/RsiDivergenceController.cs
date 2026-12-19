using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PortfolioManager.Api.Services;

namespace PortfolioManager.Api.Controllers;

/// <summary>
/// Read-only RSI divergence evidence (Backlog #6) for Watchlist, Portfolio, Trading Opportunities and the Dashboard. Technical evidence only:
/// never an instruction. With <c>RsiDivergence:PublishEnabled=false</c> it returns <c>enabled: false</c> and no items. No provider call.
/// </summary>
[Authorize(Roles = "Admin,Trader")]
[ApiController]
[Route("api/rsi-divergence")]
public sealed class RsiDivergenceController(IRsiDivergenceEvidenceService service) : ControllerBase
{
    private string CurrentUserId() => User.FindFirstValue(ClaimTypes.NameIdentifier) ?? string.Empty;

    /// <summary>Comma-separated symbols, e.g. <c>?symbols=CP.TO,AEM.TO</c> (at most 500).</summary>
    [HttpGet("evidence")]
    public async Task<ActionResult<RsiDivergenceEvidenceResponse>> GetEvidence([FromQuery] string? symbols, CancellationToken ct)
    {
        var list = (symbols ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return Ok(await service.GetAsync(CurrentUserId(), list, ct));
    }

    /// <summary>Last post-settle pass: evaluated session, refresh time, freshness, confirmed and recorded counts, skip reason. Read-only, no provider call.</summary>
    [HttpGet("status")]
    public async Task<ActionResult<RsiDivergenceStatusDto>> GetStatus(CancellationToken ct) =>
        Ok(await service.GetStatusAsync(CurrentUserId(), ct));
}

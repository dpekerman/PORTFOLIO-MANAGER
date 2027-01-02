using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using PortfolioManager.Api.Data;
using PortfolioManager.Api.Models;
using PortfolioManager.Api.Services;

namespace PortfolioManager.Api.Controllers;

[Authorize]
[ApiController]
[Route("api/trading-decisions")]
public sealed class TradingDecisionsController(
    ITradingDecisionsService service,
    ITradingDecisionPlanService plans,
    AppDbContext db,
    TradingDecisionMonitorOptions monitorOptions) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<TradingDecisionsResponse>> Get(CancellationToken ct) =>
        Ok(await service.GetAsync(CurrentUserId(), ct));

    [HttpPost("refresh-quotes")]
    public async Task<ActionResult<TradingDecisionsResponse>> RefreshQuotes(CancellationToken ct) =>
        Ok(await service.RefreshQuotesAsync(CurrentUserId(), ct));

    [HttpGet("monitor-status")]
    public async Task<ActionResult<object>> GetMonitorStatus(CancellationToken ct)
    {
        var userId = CurrentUserId();
        var latestRun = await db.TradingDecisionMonitorRuns.AsNoTracking()
            .Where(r => r.UserId == userId)
            .OrderByDescending(r => r.StartedAtUtc)
            .Select(r => new
            {
                r.StartedAtUtc,
                r.CompletedAtUtc,
                r.TradingDate,
                r.Status,
                r.SymbolsRequested,
                r.UsableQuotes,
                r.TransitionsCreated,
                r.EventsCreated,
                r.DeliveriesCreated,
                r.SuppressedAmbiguousDirections,
                r.Detail,
            })
            .FirstOrDefaultAsync(ct);
        return Ok(new
        {
            monitorOptions.Enabled,
            Mode = monitorOptions.DeliveryMode,
            LiveDeliveryEnabled = monitorOptions.LiveDeliveryEnabled,
            States = await db.TradingDecisionMonitorStates.AsNoTracking().CountAsync(
                s => s.UserId == userId, ct),
            Events = await db.TradingDecisionMonitorEvents.AsNoTracking().CountAsync(
                e => e.UserId == userId, ct),
            ShadowPreviews = await db.TradingDecisionNotificationDeliveries.AsNoTracking()
                .CountAsync(d => d.Event.UserId == userId
                    && d.Mode == TradingDecisionNotificationModes.Shadow, ct),
            PendingDeliveries = await db.TradingDecisionNotificationDeliveries.AsNoTracking()
                .CountAsync(d => d.Event.UserId == userId
                    && d.Status == TradingDecisionDeliveryStates.Pending, ct),
            LatestRun = latestRun,
        });
    }

    [HttpPost("rebuild-technical-evidence")]
    public async Task<ActionResult<RebuildTradingDecisionTechnicalEvidenceResult>> RebuildTechnicalEvidence(
        CancellationToken ct)
    {
        try
        {
            return Ok(await service.RebuildTechnicalEvidenceAsync(CurrentUserId(), ct));
        }
        catch (TradingDecisionTechnicalEvidenceException ex)
        {
            return Conflict(new { title = ex.Message });
        }
    }

    [HttpPost("technical-evidence/{symbol}")]
    public async Task<ActionResult<RebuildTradingDecisionTechnicalEvidenceResult>> EnsureTechnicalEvidence(
        string symbol,
        CancellationToken ct)
    {
        try
        {
            return Ok(await service.EnsureTechnicalEvidenceAsync(CurrentUserId(), symbol, ct));
        }
        catch (TradingDecisionTechnicalEvidenceException ex)
        {
            return Conflict(new { title = ex.Message });
        }
    }

    [HttpPost("hide")]
    public async Task<IActionResult> Hide([FromBody] HideTradingDecisionRequest request, CancellationToken ct)
    {
        try
        {
            await service.HideAsync(CurrentUserId(), request.RowKey, ct);
            return NoContent();
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { title = ex.Message });
        }
    }

    [HttpGet("manual-plans")]
    public async Task<ActionResult<IReadOnlyList<TradingDecisionPlanDto>>> GetManualPlans(
        [FromQuery] bool includeArchived = false, CancellationToken ct = default)
    {
        if (includeArchived)
            return Ok(await plans.GetArchivedAsync(CurrentUserId(), ct));
        return Ok(await plans.GetActiveAsync(CurrentUserId(), ct));
    }

    [HttpPost("manual-plans")]
    public async Task<ActionResult<TradingDecisionPlanDto>> CreateManualPlan(
        [FromBody] CreateTradingDecisionPlanRequest request, CancellationToken ct)
    {
        try
        {
            var plan = await plans.CreateAsync(CurrentUserId(), request, ct);
            return CreatedAtAction(nameof(GetManualPlans), plan);
        }
        catch (TradingDecisionPlanValidationException ex) { return BadRequest(new { title = ex.Message }); }
        catch (TradingDecisionPlanConflictException ex) { return Conflict(new { title = ex.Message }); }
    }

    [HttpPut("manual-plans/{id:long}")]
    public async Task<ActionResult<TradingDecisionPlanDto>> UpdateManualPlan(
        long id, [FromBody] UpdateTradingDecisionPlanRequest request, CancellationToken ct)
    {
        try { return Ok(await plans.UpdateAsync(CurrentUserId(), id, request, ct)); }
        catch (TradingDecisionPlanValidationException ex) { return BadRequest(new { title = ex.Message }); }
        catch (TradingDecisionPlanConflictException ex) { return Conflict(new { title = ex.Message }); }
    }

    [HttpPost("manual-plans/{id:long}/replace")]
    public async Task<ActionResult<TradingDecisionPlanDto>> ReplaceManualPlan(
        long id, [FromBody] ReplaceTradingDecisionPlanRequest request, CancellationToken ct)
    {
        try { return Ok(await plans.ReplaceAsync(CurrentUserId(), id, request, ct)); }
        catch (TradingDecisionPlanValidationException ex) { return BadRequest(new { title = ex.Message }); }
        catch (TradingDecisionPlanConflictException ex) { return Conflict(new { title = ex.Message }); }
    }

    [HttpPost("manual-plans/{id:long}/archive")]
    public async Task<IActionResult> ArchiveManualPlan(
        long id, [FromBody] ArchiveTradingDecisionPlanRequest request, CancellationToken ct)
    {
        try
        {
            await plans.ArchiveAsync(CurrentUserId(), id, request, ct);
            return NoContent();
        }
        catch (TradingDecisionPlanValidationException ex) { return BadRequest(new { title = ex.Message }); }
        catch (TradingDecisionPlanConflictException ex) { return Conflict(new { title = ex.Message }); }
    }

    [HttpPost("manual-plans/{id:long}/restore")]
    public async Task<ActionResult<TradingDecisionPlanDto>> RestoreManualPlan(
        long id, [FromBody] RestoreTradingDecisionPlanRequest request, CancellationToken ct)
    {
        try { return Ok(await plans.RestoreAsync(CurrentUserId(), id, request, ct)); }
        catch (TradingDecisionPlanValidationException ex) { return BadRequest(new { title = ex.Message }); }
        catch (TradingDecisionPlanConflictException ex) { return Conflict(new { title = ex.Message }); }
    }

    [HttpPost("manual-plans/reconcile-approved")]
    public async Task<ActionResult<SeedTradingDecisionPlansResult>> ReconcileApproved(CancellationToken ct)
    {
        try { return Ok(await plans.ReconcileApprovedAsync(CurrentUserId(), ct)); }
        catch (TradingDecisionPlanForbiddenException ex) { return StatusCode(StatusCodes.Status403Forbidden, new { title = ex.Message }); }
        catch (TradingDecisionPlanValidationException ex) { return BadRequest(new { title = ex.Message }); }
        catch (TradingDecisionPlanConflictException ex) { return Conflict(new { title = ex.Message }); }
    }

    private string CurrentUserId() => User.FindFirstValue(ClaimTypes.NameIdentifier) ?? string.Empty;
}

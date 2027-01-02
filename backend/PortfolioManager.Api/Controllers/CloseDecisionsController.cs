using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PortfolioManager.Api.Services;

namespace PortfolioManager.Api.Controllers;

[Authorize]
[ApiController]
[Route("api/close-decisions")]
public sealed class CloseDecisionsController(
    ICloseDecisionEffectivenessService effectiveness,
    IFinalActionAtTradeBackfillService backfill) : ControllerBase
{
    /// <summary>Post-close effectiveness of closing transactions (Transactions → Analytics). Read-only.</summary>
    [HttpGet("effectiveness")]
    public async Task<ActionResult<CloseDecisionEffectivenessDto>> Get(
        [FromQuery] string role = "All",
        [FromQuery] string period = "5D",
        [FromQuery] DateOnly? toDate = null,
        [FromQuery] DateOnly? customDate = null,
        [FromQuery] DateOnly? closedFrom = null,
        [FromQuery] DateOnly? closedTo = null,
        [FromQuery] string groupBy = "Source",
        CancellationToken ct = default)
    {
        try
        {
            return Ok(await effectiveness.GetAsync(
                new CloseDecisionQuery(role, period, toDate, customDate, closedFrom, closedTo, groupBy), ct));
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
    }

    /// <summary>
    /// Admin only. Links existing closing transactions to genuinely persisted earlier FINAL ACTION evaluations; rows
    /// without evidence are recorded as Unavailable. Dry run by default, never overwrites an existing snapshot.
    /// </summary>
    [Authorize(Roles = "Admin")]
    [HttpPost("final-action-at-trade/backfill")]
    public async Task<ActionResult<FinalActionBackfillResult>> Backfill([FromQuery] bool dryRun = true, CancellationToken ct = default)
        => Ok(await backfill.RunAsync(dryRun, ct));
}

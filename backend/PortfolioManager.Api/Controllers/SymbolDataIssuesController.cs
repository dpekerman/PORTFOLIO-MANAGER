using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PortfolioManager.Api.Services;

namespace PortfolioManager.Api.Controllers;

/// <summary>Per-symbol market-data problems found by automation. Dismissing one hides it until the symbol recovers.</summary>
[Authorize(Roles = "Admin,Trader")]
[ApiController]
[Route("api/symbol-data-issues")]
public sealed class SymbolDataIssuesController(ISymbolDataIssueService issues) : ControllerBase
{
    private string CurrentUserId() => User.FindFirstValue(ClaimTypes.NameIdentifier) ?? string.Empty;

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<SymbolDataIssueDto>>> List(
        [FromQuery] bool includeDismissed, [FromQuery] bool includeResolved, CancellationToken ct) =>
        Ok(await issues.ListAsync(CurrentUserId(), includeDismissed, includeResolved, ct));

    [HttpPost("{id:int}/dismiss")]
    public async Task<IActionResult> Dismiss(int id, CancellationToken ct) =>
        await issues.DismissAsync(CurrentUserId(), id, ct) ? NoContent() : NotFound();

    [HttpPost("{id:int}/restore")]
    public async Task<IActionResult> Restore(int id, CancellationToken ct) =>
        await issues.RestoreAsync(CurrentUserId(), id, ct) ? NoContent() : NotFound();
}

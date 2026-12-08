using Microsoft.EntityFrameworkCore;
using PortfolioManager.Api.Data;
using PortfolioManager.Api.Services;

namespace PortfolioManager.Tests;

public sealed class SymbolDataIssueServiceTests
{
    private static SymbolDataIssueService Service() =>
        new(new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options));

    private static SymbolIssueInput Bip(string reason = "Stale: AWAITING_STALE_DATA") => new("bip-un.to", reason, "2026-11-30");

    [Fact]
    public async Task Repeated_failures_update_one_row_instead_of_adding_errors()
    {
        var svc = Service();
        await svc.SyncAsync("u", "FinalAction", [Bip()]);
        await svc.SyncAsync("u", "FinalAction", [Bip()]);

        var issue = Assert.Single(await svc.ListAsync("u", false, false));
        Assert.Equal("BIP-UN.TO", issue.Symbol);
        Assert.Equal(2, issue.OccurrenceCount);
    }

    [Fact]
    public async Task Dismissed_symbols_are_muted_and_hidden_until_they_recover()
    {
        var svc = Service();
        await svc.SyncAsync("u", "FinalAction", [Bip()]);
        var id = (await svc.ListAsync("u", false, false)).Single().Id;
        Assert.True(await svc.DismissAsync("u", id));

        var muted = await svc.SyncAsync("u", "FinalAction", [Bip()]);
        Assert.Contains("BIP-UN.TO", muted);
        Assert.Empty(await svc.ListAsync("u", false, false));

        await svc.SyncAsync("u", "FinalAction", []);
        Assert.Empty(await svc.ListAsync("u", true, false));

        // A recurrence after recovery is shown again.
        var mutedAgain = await svc.SyncAsync("u", "FinalAction", [Bip()]);
        Assert.Empty(mutedAgain);
        Assert.Single(await svc.ListAsync("u", false, false));
    }

    [Fact]
    public async Task Issues_are_scoped_to_their_owner()
    {
        var svc = Service();
        await svc.SyncAsync("u", "FinalAction", [Bip()]);
        var id = (await svc.ListAsync("u", false, false)).Single().Id;

        Assert.False(await svc.DismissAsync("other", id));
        Assert.Empty(await svc.ListAsync("other", true, true));
    }
}

using System.Net;
using System.Net.Http.Json;

namespace Sangha.Tests;

/// <summary>Day-end and day-begin, run against their own databases because they change the day.</summary>
public sealed class DayTests(DayFixture api) : IClassFixture<DayFixture>
{
    [Fact]
    public async Task Day_end_waits_for_approvals_then_blocks_postings_until_the_next_day_opens()
    {
        var cashier = await api.LoginAsync("cashier1");
        var manager = await api.LoginAsync("manager1");

        // Cashiers cannot close the day
        Assert.Equal(HttpStatusCode.Forbidden, (await cashier.PostAsync("/api/day/close", null)).StatusCode);

        // A pending approval blocks day-end
        await cashier.PostAsJsonAsync("/api/accounts/SB-KLD-000002/deposits", new { amount = "60000.00", idempotencyKey = Json.Key() });
        var pending = await (await cashier.PostAsJsonAsync("/api/accounts/SB-KLD-000002/withdrawals",
            new { amount = "55000.00", idempotencyKey = Json.Key() })).BodyAsync();
        var blocked = await manager.PostAsync("/api/day/close", null);
        Assert.Equal(HttpStatusCode.Conflict, blocked.StatusCode);
        Assert.Equal("PENDING_APPROVALS", (await blocked.BodyAsync()).GetProperty("code").GetString());

        // Reject it, then the day closes
        var reject = await manager.PostAsJsonAsync($"/api/approvals/{pending.GetProperty("approvalId").GetInt64()}/reject", new { reason = "Member left" });
        Assert.Equal(HttpStatusCode.NoContent, reject.StatusCode);
        await api.HandOverAllCashAsync();
        var closed = await manager.PostAsync("/api/day/close", null);
        Assert.Equal(HttpStatusCode.OK, closed.StatusCode);

        // No postings on a closed day
        var late = await cashier.PostAsJsonAsync("/api/accounts/SB-KLD-000001/deposits", new { amount = "10.00", idempotencyKey = Json.Key() });
        Assert.Equal(HttpStatusCode.Conflict, late.StatusCode);
        Assert.Equal("DAY_NOT_OPEN", (await late.BodyAsync()).GetProperty("code").GetString());

        // The next day cannot be earlier than the last one
        var backwards = await manager.PostAsJsonAsync("/api/day/open", new { businessDate = "2026-10-29" });
        Assert.Equal(HttpStatusCode.Conflict, backwards.StatusCode);

        var opened = await manager.PostAsJsonAsync("/api/day/open", new { businessDate = "2026-10-31" });
        Assert.Equal(HttpStatusCode.OK, opened.StatusCode);
        var ok = await cashier.PostAsJsonAsync("/api/accounts/SB-KLD-000001/deposits", new { amount = "10.00", idempotencyKey = Json.Key() });
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
    }
}

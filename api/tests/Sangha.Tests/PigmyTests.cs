using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Sangha.Core.Deposits;

namespace Sangha.Tests;

public sealed class PigmyMathTests
{
    [Fact]
    public void Interest_is_on_daily_balances()
    {
        var open = new DateOnly(2026, 1, 1);
        var maturity = open.AddMonths(12);
        // ₹100 held a full year at 4% earns ₹4; ₹100 held half the days earns about half
        Assert.Equal(4.00m, PigmyMath.Interest([(open, 100m)], maturity, maturity, 4));
        var mid = open.AddDays(182);
        Assert.Equal(PigmyMath.Round(100m * (maturity.DayNumber - mid.DayNumber) * 4 / 36500m), PigmyMath.Interest([(mid, 100m)], maturity, maturity, 4));
        // ₹10 a day for 365 days: each amount earns for the days it was held
        var daily = Enumerable.Range(0, 365).Select(i => (open.AddDays(i), 10m)).ToList();
        var expected = PigmyMath.Round(daily.Sum(d => 10m * (maturity.DayNumber - d.Item1.DayNumber) * 4 / 36500m));
        Assert.Equal(expected, PigmyMath.Interest(daily, maturity, maturity, 4));
        // After maturity: the after-maturity rate on everything held
        Assert.Equal(PigmyMath.Round(4m + 100m * 30 * 3 / 36500m), PigmyMath.Interest([(open, 100m)], maturity.AddDays(30), maturity, 4, 3));
    }

    [Fact]
    public void Months_held_count_whole_months()
    {
        Assert.Equal(0, PigmyMath.MonthsHeld(new DateOnly(2026, 1, 31), new DateOnly(2026, 2, 27)));
        Assert.Equal(1, PigmyMath.MonthsHeld(new DateOnly(2026, 1, 15), new DateOnly(2026, 2, 15)));
        Assert.Equal(5, PigmyMath.MonthsHeld(new DateOnly(2026, 1, 15), new DateOnly(2026, 7, 14)));
        Assert.Equal(6, PigmyMath.MonthsHeld(new DateOnly(2026, 1, 15), new DateOnly(2026, 7, 15)));
    }
}

public sealed class PigmyTests(PigmyFixture api) : IClassFixture<PigmyFixture>
{
    private static decimal Dec(JsonElement e) => decimal.Parse(e.ValueKind == JsonValueKind.String ? e.GetString()! : e.GetRawText(), CultureInfo.InvariantCulture);

    [Fact]
    public async Task Agent_collects_cashier_receives_commission_is_paid_and_early_closure_deducts()
    {
        var manager = await api.LoginAsync("manager1");
        var clerk = await api.LoginAsync("clerk1");
        var cashier = await api.LoginAsync("cashier1");
        var agent = await api.LoginAsync("agent1");

        var agents = await (await manager.GetAsync("/api/pigmy/agents")).BodyAsync();
        var agentId = agents[0].GetProperty("id").GetInt32();

        // Opening: ₹50 a day, no money changes hands yet
        var opened = await (await clerk.PostAsJsonAsync("/api/pigmy", new { memberId = 1, schemeCode = "PG12", dailyAmount = 50, agentId })).BodyAsync();
        var no = opened.GetProperty("accountNo").GetString()!;
        Assert.Equal(0m, Dec(opened.GetProperty("balance")));

        // The agent sees the member on their list and collects
        var route = await (await agent.GetAsync("/api/pigmy/route")).BodyAsync();
        Assert.Contains(route.GetProperty("items").EnumerateArray(), i => i.GetProperty("accountNo").GetString() == no);
        var got = await (await agent.PostAsJsonAsync("/api/pigmy/collect", new { accountNo = no, amount = "100", idempotencyKey = Json.Key() })).BodyAsync();
        Assert.Equal(100m, Dec(got.GetProperty("balance")));
        // More than a month at once goes through the counter; an agent cannot post office sheets
        Assert.Equal("TOO_MUCH_AT_ONCE", await (await agent.PostAsJsonAsync("/api/pigmy/collect", new { accountNo = no, amount = "1600", idempotencyKey = Json.Key() })).CodeAsync());
        Assert.Equal(HttpStatusCode.Forbidden, (await agent.PostAsJsonAsync("/api/pigmy/sheet", new { agentId, lines = new[] { new { accountNo = no, amount = 10 } }, idempotencyKey = Json.Key() })).StatusCode);
        // The agent does not see members, only their list
        Assert.Equal(HttpStatusCode.Forbidden, (await agent.GetAsync("/api/members")).StatusCode);

        // A clerk enters the rest of the agent's day from the book
        var sheetKey = Json.Key();
        var sheet = await (await clerk.PostAsJsonAsync("/api/pigmy/sheet", new { agentId, lines = new[] { new { accountNo = no, amount = 50 } }, idempotencyKey = sheetKey })).BodyAsync();
        Assert.Equal(50m, Dec(sheet.GetProperty("total")));
        var again = await (await clerk.PostAsJsonAsync("/api/pigmy/sheet", new { agentId, lines = new[] { new { accountNo = no, amount = 50 } }, idempotencyKey = sheetKey })).BodyAsync();
        Assert.Equal(sheet.GetProperty("voucherNo").GetString(), again.GetProperty("voucherNo").GetString());

        var held = (await (await manager.GetAsync("/api/pigmy/agents")).BodyAsync())[0];
        Assert.Equal(150m, Dec(held.GetProperty("cashHeld")));
        Assert.Equal(150m, Dec(held.GetProperty("todayCollected")));

        // The cashier receives ₹140: ₹10 short, recorded with a reason
        Assert.Equal("REMARKS_REQUIRED", await (await cashier.PostAsJsonAsync($"/api/pigmy/agents/{agentId}/handover", new { counted = 140, idempotencyKey = Json.Key() })).CodeAsync());
        var ho = await (await cashier.PostAsJsonAsync($"/api/pigmy/agents/{agentId}/handover", new { counted = 140, remarks = "Short by ten; agent to bring tomorrow", idempotencyKey = Json.Key() })).BodyAsync();
        Assert.Equal(10m, Dec(ho.GetProperty("short")));
        held = (await (await manager.GetAsync("/api/pigmy/agents")).BodyAsync())[0];
        Assert.Equal(0m, Dec(held.GetProperty("cashHeld")));

        // The day's sheet lists both collections
        var day = (await (await manager.GetAsync("/api/pigmy/route?agentId=" + agentId)).BodyAsync()).GetProperty("day").GetString();
        var daySheet = await (await agent.GetAsync($"/api/pigmy/agents/{agentId}/day?date={day}")).BodyAsync();
        Assert.Equal(2, daySheet.GetProperty("rows").GetArrayLength());
        Assert.Equal(150m, Dec(daySheet.GetProperty("total")));

        // Early closure in the first months: no interest, 3% kept; only the manager may do it
        var view = await (await clerk.GetAsync($"/api/pigmy/{no}")).BodyAsync();
        var closure = view.GetProperty("closure");
        Assert.Equal("TOO_EARLY", closure.GetProperty("basis").GetString());
        Assert.Equal(4.50m, Dec(closure.GetProperty("deduction")));
        Assert.Equal(145.50m, Dec(closure.GetProperty("payable")));
        Assert.Equal(HttpStatusCode.Forbidden, (await clerk.PostAsJsonAsync($"/api/pigmy/{no}/close", new { to = "SB", idempotencyKey = Json.Key() })).StatusCode);
        var closed = await (await manager.PostAsJsonAsync($"/api/pigmy/{no}/close", new { to = "SB", idempotencyKey = Json.Key() })).BodyAsync();
        Assert.Equal(145.50m, Dec(closed.GetProperty("payable")));
        Assert.Equal("CLOSED", (await (await clerk.GetAsync($"/api/pigmy/{no}")).BodyAsync()).GetProperty("status").GetString());
        Assert.Equal("PIGMY_CLOSED", await (await agent.PostAsJsonAsync("/api/pigmy/collect", new { accountNo = no, amount = "10", idempotencyKey = Json.Key() })).CodeAsync());

        // A second member saves with the same agent; this one was taken without a signal and sent later
        var no2 = (await (await clerk.PostAsJsonAsync("/api/pigmy", new { memberId = 2, schemeCode = "PG12", dailyAmount = 100, agentId })).BodyAsync()).GetProperty("accountNo").GetString()!;
        var late = await (await agent.PostAsJsonAsync("/api/pigmy/collect", new { accountNo = no2, amount = "200", idempotencyKey = Json.Key(), takenAt = DateTimeOffset.UtcNow.AddHours(-2) })).BodyAsync();
        Assert.Equal(200m, Dec(late.GetProperty("balance")));
        Assert.Equal(HttpStatusCode.OK, (await cashier.PostAsJsonAsync($"/api/pigmy/agents/{agentId}/handover", new { counted = 200, idempotencyKey = Json.Key() })).StatusCode);

        // Agent-wise report for the month
        var month = DateOnly.Parse(day!, CultureInfo.InvariantCulture);
        var monthStart = new DateOnly(month.Year, month.Month, 1);
        var rep = await (await manager.GetAsync($"/api/reports/pigmy-collections?from={monthStart:yyyy-MM-dd}&to={monthStart.AddMonths(1).AddDays(-1):yyyy-MM-dd}")).BodyAsync();
        Assert.Equal(350m, Dec(rep.GetProperty("collected")));
        Assert.Equal(340m, Dec(rep.GetProperty("handedOver")));
        Assert.Equal(10m, Dec(rep.GetProperty("short")));
        Assert.Equal(HttpStatusCode.Forbidden, (await agent.GetAsync($"/api/reports/pigmy-collections?from={monthStart:yyyy-MM-dd}&to={monthStart:yyyy-MM-dd}")).StatusCode);

        // Next month: commission is 3% of ₹350, less the 3% already paid on the ₹150 of the account closed early
        Assert.Equal("MONTH_NOT_OVER", await (await manager.PostAsJsonAsync("/api/pigmy/commission", new { month })).CodeAsync());
        await api.HandOverAllCashAsync();
        Assert.Equal(HttpStatusCode.OK, (await manager.PostAsync("/api/day/close", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await manager.PostAsJsonAsync("/api/day/open", new { businessDate = month.AddMonths(1).AddDays(2 - month.AddMonths(1).Day).ToString("yyyy-MM-dd") })).StatusCode);
        var preview = await (await manager.GetAsync($"/api/pigmy/commission?month={month:yyyy-MM-01}")).BodyAsync();
        Assert.Equal(6.00m, Dec(preview.GetProperty("total")));
        Assert.Equal(10.50m, Dec(preview.GetProperty("rows")[0].GetProperty("gross")));
        Assert.Equal(4.50m, Dec(preview.GetProperty("rows")[0].GetProperty("recovery")));
        var booked = await (await manager.PostAsJsonAsync("/api/pigmy/commission", new { month = new DateOnly(month.Year, month.Month, 1) })).BodyAsync();
        Assert.True(booked.GetProperty("posted").GetBoolean());
        Assert.Equal("COMMISSION_POSTED", await (await manager.PostAsJsonAsync("/api/pigmy/commission", new { month = new DateOnly(month.Year, month.Month, 1) })).CodeAsync());
        var id = booked.GetProperty("rows")[0].GetProperty("id").GetInt64();
        Assert.Equal("VALIDATION", await (await cashier.PostAsJsonAsync($"/api/pigmy/commission/{id}/pay", new { via = "SB", idempotencyKey = Json.Key() })).CodeAsync());
        // An empty drawer cannot pay cash; once the agent's savings account is linked, it goes there
        Assert.Equal("INSUFFICIENT_BALANCE", await (await cashier.PostAsJsonAsync($"/api/pigmy/commission/{id}/pay", new { via = "CASH", idempotencyKey = Json.Key() })).CodeAsync());
        Assert.Equal(HttpStatusCode.OK, (await manager.PutAsJsonAsync($"/api/pigmy/agents/{agentId}", new { userId = 0, memberId = 2, commissionPct = 3, securityDeposit = 0, area = "Market", isActive = true })).StatusCode);
        var paid = await (await cashier.PostAsJsonAsync($"/api/pigmy/commission/{id}/pay", new { via = "SB", idempotencyKey = Json.Key() })).BodyAsync();
        Assert.Equal("SB", paid.GetProperty("paidVia").GetString());
        Assert.Equal("COMMISSION_PAID", await (await cashier.PostAsJsonAsync($"/api/pigmy/commission/{id}/pay", new { via = "SB", idempotencyKey = Json.Key() })).CodeAsync());
        Assert.Equal(6.00m, Dec(paid.GetProperty("amount")));

        // A loan against the pigmy balance: up to 75% of it
        var admin = await api.LoginAsync("admin");
        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsJsonAsync("/api/dl/settings", new { ltv = 90, margin = 2, penal = 2, minAmount = 100, pigmyLtv = 75 })).StatusCode);
        var quote = await (await manager.GetAsync($"/api/dl/quote?deposit={no2}")).BodyAsync();
        Assert.Equal("PIGMY", quote.GetProperty("depositKind").GetString());
        Assert.Equal(150m, Dec(quote.GetProperty("eligible")));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await manager.PostAsJsonAsync("/api/dl", new { depositAccountNo = no2, amount = 151, disburseTo = "SB", idempotencyKey = Json.Key() })).StatusCode);
        var loan = await (await manager.PostAsJsonAsync("/api/dl", new { depositAccountNo = no2, amount = 150, disburseTo = "SB", idempotencyKey = Json.Key() })).BodyAsync();
        var loanId = loan.GetProperty("id").GetInt64();

        // Closing the pigmy early pays the loan first; the member gets the rest
        var lien = await (await manager.GetAsync($"/api/dl/lien/{no2}")).BodyAsync();
        var toSettle = Dec(lien.GetProperty("toSettle"));
        var quote2 = (await (await manager.GetAsync($"/api/pigmy/{no2}")).BodyAsync()).GetProperty("closure");
        var closed2 = await (await manager.PostAsJsonAsync($"/api/pigmy/{no2}/close", new { to = "SB", idempotencyKey = Json.Key() })).BodyAsync();
        Assert.Equal(Dec(quote2.GetProperty("payable")) - toSettle, Dec(closed2.GetProperty("payable")));
        Assert.Equal("CLOSED", (await (await manager.GetAsync($"/api/dl/{loanId}")).BodyAsync()).GetProperty("status").GetString());

        // A new agent joins; the old agent's members move to them
        var user = await (await admin.PostAsJsonAsync("/api/users", new { username = "agent.two", fullName = "Shivu (pigmy agent)", preferredLang = "kn", roles = new[] { new { branchId = 1, role = "AGENT" } } })).BodyAsync();
        var userId = user.GetProperty("user").GetProperty("id").GetInt64();
        var agent2 = (await (await manager.PostAsJsonAsync("/api/pigmy/agents", new { userId, commissionPct = 2.5, securityDeposit = 0, area = "Bus stand", isActive = true })).BodyAsync()).GetProperty("id").GetInt32();
        var no3 = (await (await clerk.PostAsJsonAsync("/api/pigmy", new { memberId = 1, schemeCode = "PG24", dailyAmount = 20, agentId })).BodyAsync()).GetProperty("accountNo").GetString()!;
        Assert.Equal("AGENT_HAS_ACCOUNTS", await (await manager.PutAsJsonAsync($"/api/pigmy/agents/{agentId}", new { userId = 0, memberId = 2, commissionPct = 3, securityDeposit = 0, area = "Market", isActive = false })).CodeAsync());
        Assert.Equal(HttpStatusCode.Forbidden, (await clerk.PostAsJsonAsync($"/api/pigmy/agents/{agentId}/move", new { toAgentId = agent2 })).StatusCode);
        Assert.Equal("VALIDATION", await (await manager.PostAsJsonAsync($"/api/pigmy/agents/{agentId}/move", new { toAgentId = agentId })).CodeAsync());
        var moved = await (await manager.PostAsJsonAsync($"/api/pigmy/agents/{agentId}/move", new { toAgentId = agent2 })).BodyAsync();
        Assert.Equal(1, moved.GetProperty("moved").GetInt32());
        Assert.Equal("NOTHING_TO_MOVE", await (await manager.PostAsJsonAsync($"/api/pigmy/agents/{agentId}/move", new { toAgentId = agent2 })).CodeAsync());
        Assert.Equal(agent2, (await (await clerk.GetAsync($"/api/pigmy/{no3}")).BodyAsync()).GetProperty("agentId").GetInt32());
        Assert.Equal(HttpStatusCode.Forbidden, (await agent.PostAsJsonAsync("/api/pigmy/collect", new { accountNo = no3, amount = "20", idempotencyKey = Json.Key() })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await manager.PutAsJsonAsync($"/api/pigmy/agents/{agentId}", new { userId = 0, memberId = 2, commissionPct = 3, securityDeposit = 0, area = "Market", isActive = false })).StatusCode);
    }
}

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Sangha.Core.Deposits;

namespace Sangha.Tests;

public sealed class SavingsInterestMathTests
{
    [Theory]
    [InlineData("MONTHLY", 1, true)] [InlineData("MONTHLY", 7, true)]
    [InlineData("QUARTERLY", 6, true)] [InlineData("QUARTERLY", 12, true)] [InlineData("QUARTERLY", 1, false)]
    [InlineData("HALF_YEARLY", 9, true)] [InlineData("HALF_YEARLY", 3, true)] [InlineData("HALF_YEARLY", 12, false)]
    [InlineData("YEARLY", 3, true)] [InlineData("YEARLY", 9, false)]
    public void Periods_follow_the_financial_year(string frequency, int month, bool ends) =>
        Assert.Equal(ends, SavingsInterestService.EndsPeriod(frequency, month));

    [Fact]
    public void A_month_is_one_twelfth_of_the_yearly_rate_on_the_lowest_balance()
    {
        Assert.Equal(40m, SavingsInterestService.MonthInterest(12000, 4));
        Assert.Equal(0m, SavingsInterestService.MonthInterest(-50, 4));
        Assert.Equal(13m, SavingsInterestService.RoundTotal(13.3333m, rupee: true));
        Assert.Equal(14m, SavingsInterestService.RoundTotal(13.5m, rupee: true));
        Assert.Equal(13.33m, SavingsInterestService.RoundTotal(13.3333m, rupee: false));
    }
}

/// <summary>Interest on the lowest balance from the 10th, worked through real days of deposits and withdrawals.</summary>
public sealed class SavingsInterestTests(SavingsInterestFixture api) : IClassFixture<SavingsInterestFixture>
{
    private static decimal Dec(JsonElement e) => decimal.Parse(e.ValueKind == JsonValueKind.String ? e.GetString()! : e.GetRawText(), System.Globalization.CultureInfo.InvariantCulture);
    private static async Task<decimal> BalanceAsync(HttpClient c, string acct) => Dec((await (await c.GetAsync($"/api/accounts/{acct}")).BodyAsync()).GetProperty("balance"));

    private async Task NextDayAsync(HttpClient manager, string date)
    {
        await api.HandOverAllCashAsync();
        Assert.Equal(HttpStatusCode.OK, (await manager.PostAsync("/api/day/close", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await manager.PostAsJsonAsync("/api/day/open", new { businessDate = date })).StatusCode);
    }

    [Fact]
    public async Task Interest_runs_month_by_month_and_can_be_taken_back()
    {
        var manager = await api.LoginAsync("manager1");
        var cashier = await api.LoginAsync("cashier1");
        var clerk = await api.LoginAsync("clerk1");

        // Monthly, from the 10th, to the paisa (no rounding) so the sums can be checked
        Assert.Equal(HttpStatusCode.Forbidden, (await clerk.PutAsJsonAsync("/api/savings/interest/settings", new { frequency = "MONTHLY", fromDay = 10, roundRupee = false, rate = 4, seniorExtra = 0.5 })).StatusCode);
        var set = await (await manager.PutAsJsonAsync("/api/savings/interest/settings", new { frequency = "MONTHLY", fromDay = 10, roundRupee = false, rate = 4, seniorExtra = 0.5 })).BodyAsync();
        Assert.Equal("MONTHLY", set.GetProperty("frequency").GetString());

        var sb1 = await BalanceAsync(cashier, "SB-KLD-000001");
        var sb2 = await BalanceAsync(cashier, "SB-KLD-000002");
        // Nothing is due before the month ends
        var early = await (await manager.GetAsync("/api/savings/interest/preview")).BodyAsync();
        Assert.Equal(0, early.GetProperty("dueEnds").GetArrayLength());
        Assert.Equal(JsonValueKind.String, early.GetProperty("problem").ValueKind);

        // November: SB-1 gets ₹1,000 on the 5th and gives ₹2,000 on the 20th, so its lowest from the 10th is ₹2,000 less
        await NextDayAsync(manager, "2026-11-05");
        await cashier.PostAsJsonAsync("/api/accounts/SB-KLD-000001/deposits", new { amount = "1000.00", idempotencyKey = Json.Key() });
        await NextDayAsync(manager, "2026-11-20");
        var drawer = (await (await cashier.GetAsync("/api/cash/position")).BodyAsync()).GetProperty("myDrawer").GetString();
        (await manager.PostAsJsonAsync("/api/cash/issue", new { drawerAccountNo = drawer, amount = "5000", idempotencyKey = Json.Key() })).EnsureSuccessStatusCode();
        (await cashier.PostAsJsonAsync("/api/accounts/SB-KLD-000001/withdrawals", new { amount = "2000.00", idempotencyKey = Json.Key() })).EnsureSuccessStatusCode();
        await NextDayAsync(manager, "2026-12-01");

        var preview = await (await manager.GetAsync("/api/savings/interest/preview?periodTo=2026-11-30")).BodyAsync();
        Assert.Equal("2026-10-01", preview.GetProperty("periodFrom").GetString());
        Assert.Equal(2, preview.GetProperty("dueEnds").GetArrayLength());          // 31 Oct and 30 Nov
        var lines = preview.GetProperty("lines").EnumerateArray().ToDictionary(l => l.GetProperty("accountNo").GetString()!);
        var one = lines["SB-KLD-000001"];
        // October: opened on the 30th, so the lowest from the 10th is nil
        Assert.Equal(0m, Dec(one.GetProperty("months")[0].GetProperty("minBalance")));
        Assert.Equal(sb1 - 1000, Dec(one.GetProperty("months")[1].GetProperty("minBalance")));   // 5000 + 1000 − 2000
        var expected1 = Math.Round((sb1 - 1000) * 4 / 1200m, 2, MidpointRounding.AwayFromZero);
        Assert.Equal(expected1, Dec(one.GetProperty("interest")));
        var expected2 = Math.Round(sb2 * 4 / 1200m, 2, MidpointRounding.AwayFromZero);
        Assert.Equal(expected2, Dec(lines["SB-KLD-000002"].GetProperty("interest")));

        // Only the manager posts; a period not yet ended is refused
        Assert.Equal(HttpStatusCode.Forbidden, (await clerk.PostAsJsonAsync("/api/savings/interest/runs", new { periodTo = "2026-11-30", idempotencyKey = Json.Key() })).StatusCode);
        Assert.Equal("PERIOD_NOT_DUE", (await (await manager.PostAsJsonAsync("/api/savings/interest/runs", new { periodTo = "2026-12-31", idempotencyKey = Json.Key() })).BodyAsync()).GetProperty("code").GetString());

        // October alone: nothing to pay, but the month is marked done
        var oct = await (await manager.PostAsJsonAsync("/api/savings/interest/runs", new { periodTo = "2026-10-31", idempotencyKey = Json.Key() })).BodyAsync();
        Assert.Equal(0m, Dec(oct.GetProperty("run").GetProperty("total")));
        var nov = await (await manager.PostAsJsonAsync("/api/savings/interest/runs", new { periodTo = "2026-11-30", idempotencyKey = Json.Key() })).BodyAsync();
        Assert.Equal("2026-11-01", nov.GetProperty("run").GetProperty("periodFrom").GetString());
        Assert.Equal(sb1 - 1000 + expected1, await BalanceAsync(cashier, "SB-KLD-000001"));
        // November cannot be paid twice
        var again = await (await manager.GetAsync("/api/savings/interest/preview")).BodyAsync();
        Assert.Equal("2026-12-01", again.GetProperty("periodFrom").GetString());

        // Taken back (only the latest run), then run again rounded to the rupee
        var novId = nov.GetProperty("run").GetProperty("id").GetInt64();
        Assert.Equal("NOT_LATEST_RUN", (await (await manager.PostAsJsonAsync($"/api/savings/interest/runs/{oct.GetProperty("run").GetProperty("id").GetInt64()}/reverse", new { reason = "test" })).BodyAsync()).GetProperty("code").GetString());
        var back = await (await manager.PostAsJsonAsync($"/api/savings/interest/runs/{novId}/reverse", new { reason = "Should be rounded to the rupee" })).BodyAsync();
        Assert.Equal("REVERSED", back.GetProperty("run").GetProperty("status").GetString());
        Assert.Equal(sb1 - 1000, await BalanceAsync(cashier, "SB-KLD-000001"));
        await manager.PutAsJsonAsync("/api/savings/interest/settings", new { frequency = "MONTHLY", fromDay = 10, roundRupee = true, rate = 4, seniorExtra = 0.5 });
        var rerun = await (await manager.PostAsJsonAsync("/api/savings/interest/runs", new { periodTo = "2026-11-30", idempotencyKey = Json.Key() })).BodyAsync();
        Assert.Equal(sb1 - 1000 + Math.Round((sb1 - 1000) * 4 / 1200m, 0, MidpointRounding.AwayFromZero), await BalanceAsync(cashier, "SB-KLD-000001"));
        var runs = await (await manager.GetAsync("/api/savings/interest/runs")).BodyAsync();
        Assert.Equal(3, runs.GetArrayLength());
        Assert.Equal(rerun.GetProperty("run").GetProperty("id").GetInt64(), runs[0].GetProperty("id").GetInt64());
    }
}

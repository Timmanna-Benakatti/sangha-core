using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Sangha.Core.Deposits;

namespace Sangha.Tests;

public sealed class RdMathTests
{
    [Fact]
    public void Maturity_matches_the_bank_formula()
    {
        // ₹1,000 a month for 12 months at 7.5%, compounded quarterly: P((1+i)^n − 1)/(1 − (1+i)^(−1/3)) = 12,495.69
        Assert.Equal(12495.69m, RdMath.ExpectedMaturity(1000, 12, 7.5m, new DateOnly(2026, 10, 30)));
        Assert.Equal(20385.79m, RdMath.ExpectedMaturity(500, 36, 8m, new DateOnly(2026, 1, 5)));
    }

    [Fact]
    public void Lateness_counts_each_month_or_part()
    {
        var due = new DateOnly(2026, 11, 30);
        Assert.Equal(0, RdMath.MonthsLate(due, due));
        Assert.Equal(1, RdMath.MonthsLate(due, new DateOnly(2026, 12, 1)));
        Assert.Equal(1, RdMath.MonthsLate(due, new DateOnly(2026, 12, 30)));
        Assert.Equal(2, RdMath.MonthsLate(due, new DateOnly(2027, 1, 15)));
        Assert.Equal(30m, RdMath.Fine(1000, 1.5m, 2));
        Assert.Equal(3, RdMath.DueCount(new DateOnly(2026, 10, 30), 12, new DateOnly(2027, 1, 15)));
        Assert.Equal(12, RdMath.DueCount(new DateOnly(2026, 10, 30), 12, new DateOnly(2030, 1, 1)));
    }
}

/// <summary>A recurring deposit from opening to closure: late fines, paying ahead, the stop after missed months, and closing.</summary>
public sealed class RdTests(RdFixture api) : IClassFixture<RdFixture>
{
    private static decimal Dec(JsonElement e) => decimal.Parse(e.ValueKind == JsonValueKind.String ? e.GetString()! : e.GetRawText(), System.Globalization.CultureInfo.InvariantCulture);
    private static async Task<decimal> BalanceAsync(HttpClient c, string acct) => Dec((await (await c.GetAsync($"/api/accounts/{acct}")).BodyAsync()).GetProperty("balance"));
    private static object Pay(int count, string via = "CASH", bool waive = false) => new { count, via, waiveFine = waive, idempotencyKey = Json.Key() };

    private async Task MoveToAsync(HttpClient manager, string date)
    {
        await api.HandOverAllCashAsync();
        Assert.Equal(HttpStatusCode.OK, (await manager.PostAsync("/api/day/close", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await manager.PostAsJsonAsync("/api/day/open", new { businessDate = date })).StatusCode);
    }

    [Fact]
    public async Task An_RD_from_opening_to_closing()
    {
        var cashier = await api.LoginAsync("cashier1");
        var manager = await api.LoginAsync("manager1");
        var clerk = await api.LoginAsync("clerk1");

        Assert.Equal(4, (await (await cashier.GetAsync("/api/rd/schemes")).BodyAsync()).GetArrayLength());
        Assert.Equal(HttpStatusCode.Forbidden, (await clerk.PutAsJsonAsync("/api/rd/schemes/RD12", new { code = "RD12", nameEn = "x", nameKn = "x", months = 12, rate = 9 })).StatusCode);

        // Quote and open: Ravi (a man under 60) gets the card rate; the first instalment is paid at opening
        var quote = await (await cashier.PostAsJsonAsync("/api/rd/quote", new { memberId = 1, schemeCode = "RD12", instalment = 1000 })).BodyAsync();
        Assert.Equal(7.5m, Dec(quote.GetProperty("rate")));
        Assert.Equal(12495.69m, Dec(quote.GetProperty("maturityAmount")));
        Assert.Equal(JsonValueKind.String, (await (await cashier.PostAsJsonAsync("/api/rd/quote", new { memberId = 1, schemeCode = "RD12", instalment = 50 })).BodyAsync()).GetProperty("problem").ValueKind);
        var opened = await (await cashier.PostAsJsonAsync("/api/rd", new { memberId = 1, schemeCode = "RD12", instalment = 1000, source = "CASH", idempotencyKey = Json.Key() })).BodyAsync();
        var no = opened.GetProperty("accountNo").GetString()!;
        Assert.Equal(1000m, Dec(opened.GetProperty("balance")));
        Assert.Equal(1, opened.GetProperty("instalmentsPaid").GetInt32());
        Assert.Equal("2027-10-30", opened.GetProperty("maturityDate").GetString());

        // Mid-January: November's and December's instalments are late by two months and one month
        await MoveToAsync(manager, "2027-01-15");
        var rd = await (await cashier.GetAsync($"/api/rd/{no}")).BodyAsync();
        Assert.Equal(2, rd.GetProperty("dues").GetProperty("missed").GetInt32());
        Assert.Equal(45m, Dec(rd.GetProperty("dues").GetProperty("fineNow")));         // 30 + 15
        Assert.Equal("OVERDUE", rd.GetProperty("schedule")[1].GetProperty("status").GetString());
        var paid = await (await cashier.PostAsJsonAsync($"/api/rd/{no}/pay", Pay(2))).BodyAsync();
        Assert.Equal(2045m, Dec(paid.GetProperty("total")));
        // Paying ahead: January's instalment, due on the 30th, carries no fine
        var ahead = await (await cashier.PostAsJsonAsync($"/api/rd/{no}/pay", Pay(1))).BodyAsync();
        Assert.Equal(1000m, Dec(ahead.GetProperty("total")));
        // Only a manager may waive a fine
        Assert.Equal(HttpStatusCode.Forbidden, (await cashier.PostAsJsonAsync($"/api/rd/{no}/pay", Pay(1, waive: true))).StatusCode);

        // June: four months missed, so the RD stops taking payments until the manager allows it
        await MoveToAsync(manager, "2027-06-01");
        Assert.Equal("RD_BLOCKED", (await (await cashier.PostAsJsonAsync($"/api/rd/{no}/pay", Pay(4))).BodyAsync()).GetProperty("code").GetString());
        var list = await (await manager.GetAsync("/api/rd?view=DEFAULT")).BodyAsync();
        Assert.Equal(1, list.GetProperty("defaulted").GetInt32());
        Assert.Equal(HttpStatusCode.Forbidden, (await cashier.PostAsync($"/api/rd/{no}/allow", null)).StatusCode);
        (await manager.PostAsync($"/api/rd/{no}/allow", null)).EnsureSuccessStatusCode();
        var catchUpRes = await manager.PostAsJsonAsync($"/api/rd/{no}/pay", Pay(4, "SB", waive: true));
        var catchUp = await catchUpRes.BodyAsync();
        Assert.True(catchUpRes.IsSuccessStatusCode, catchUp.ToString());
        Assert.Equal(4000m, Dec(catchUp.GetProperty("total")));
        Assert.True(Dec(catchUp.GetProperty("waived")) > 0);
        var after = await (await cashier.GetAsync($"/api/rd/{no}")).BodyAsync();
        Assert.Equal(JsonValueKind.Null, after.GetProperty("allowedAt").ValueKind);       // caught up, so the permission is spent
        Assert.Equal(8000m, Dec(after.GetProperty("balance")));

        // Early closure: only the manager, at the savings rate less 1%
        var closure = after.GetProperty("closure");
        Assert.Equal("PREMATURE", closure.GetProperty("type").GetString());
        Assert.Equal(3m, Dec(closure.GetProperty("rateApplied")));
        Assert.Equal(HttpStatusCode.Forbidden, (await cashier.PostAsJsonAsync($"/api/rd/{no}/close", new { to = "SB", idempotencyKey = Json.Key() })).StatusCode);
        var sbBefore = await BalanceAsync(manager, "SB-KLD-000001");
        var closed = await (await manager.PostAsJsonAsync($"/api/rd/{no}/close", new { to = "SB", idempotencyKey = Json.Key() })).BodyAsync();
        var payable = Dec(closed.GetProperty("payable"));
        Assert.True(payable > 8000m && payable < 8100m, payable.ToString());
        Assert.Equal(sbBefore + payable, await BalanceAsync(manager, "SB-KLD-000001"));
        var gone = await (await manager.GetAsync($"/api/rd/{no}")).BodyAsync();
        Assert.Equal("CLOSED", gone.GetProperty("status").GetString());
        Assert.Equal("RD_CLOSED", (await (await cashier.PostAsJsonAsync($"/api/rd/{no}/pay", Pay(1))).BodyAsync()).GetProperty("code").GetString());

        // Trial balance still agrees
        var tb = await (await manager.GetAsync("/api/reports/trial-balance")).BodyAsync();
        Assert.Equal(Dec(tb.GetProperty("totalDebit")), Dec(tb.GetProperty("totalCredit")));
    }
}

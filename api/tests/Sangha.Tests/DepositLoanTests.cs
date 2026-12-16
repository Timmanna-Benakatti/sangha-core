using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Sangha.Tests;

/// <summary>Loans against FDs and RDs: the limit, the lien, repaying, and settling from the deposit when it is closed.</summary>
public sealed class DepositLoanTests(DepositLoanFixture api) : IClassFixture<DepositLoanFixture>
{
    private static decimal Dec(JsonElement e) => decimal.Parse(e.ValueKind == JsonValueKind.String ? e.GetString()! : e.GetRawText(), System.Globalization.CultureInfo.InvariantCulture);
    private static async Task<decimal> BalanceAsync(HttpClient c, string acct) => Dec((await (await c.GetAsync($"/api/accounts/{acct}")).BodyAsync()).GetProperty("balance"));

    private async Task MoveToAsync(HttpClient manager, string date)
    {
        await api.HandOverAllCashAsync();
        Assert.Equal(HttpStatusCode.OK, (await manager.PostAsync("/api/day/close", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await manager.PostAsJsonAsync("/api/day/open", new { businessDate = date })).StatusCode);
    }

    [Fact]
    public async Task A_loan_against_an_FD_is_limited_held_and_settled_from_it()
    {
        var cashier = await api.LoginAsync("cashier1");
        var manager = await api.LoginAsync("manager1");
        var fd = await (await cashier.PostAsJsonAsync("/api/fd", new { memberId = 1, schemeCode = "REG", amount = "20000.00", months = 12, days = (int?)null, source = "CASH", idempotencyKey = Json.Key() })).BodyAsync();
        var fdNo = fd.GetProperty("accountNo").GetString()!;
        var fdRate = Dec(fd.GetProperty("rate"));

        // 90% of the balance, at the FD's rate + 2%, due when the FD matures
        var quote = await (await manager.GetAsync($"/api/dl/quote?deposit={fdNo}")).BodyAsync();
        Assert.Equal(18000m, Dec(quote.GetProperty("eligible")));
        Assert.Equal(fdRate + 2, Dec(quote.GetProperty("rate")));
        Assert.Equal(fd.GetProperty("maturityDate").GetString(), quote.GetProperty("dueDate").GetString());

        // Only the manager sanctions, and not above the limit
        Assert.Equal(HttpStatusCode.Forbidden, (await cashier.PostAsJsonAsync("/api/dl", new { depositAccountNo = fdNo, amount = 10000, disburseTo = "SB", idempotencyKey = Json.Key() })).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await manager.PostAsJsonAsync("/api/dl", new { depositAccountNo = fdNo, amount = 18001, disburseTo = "SB", idempotencyKey = Json.Key() })).StatusCode);
        var sb = await BalanceAsync(manager, "SB-KLD-000001");
        var loan = await (await manager.PostAsJsonAsync("/api/dl", new { depositAccountNo = fdNo, amount = 15000, disburseTo = "SB", idempotencyKey = Json.Key() })).BodyAsync();
        var id = loan.GetProperty("id").GetInt64();
        Assert.StartsWith("DL-KLD-", loan.GetProperty("accountNo").GetString());
        Assert.Equal(sb + 15000, await BalanceAsync(manager, "SB-KLD-000001"));
        // One loan per deposit
        Assert.Equal("NOT_ELIGIBLE", (await (await manager.PostAsJsonAsync("/api/dl", new { depositAccountNo = fdNo, amount = 1000, disburseTo = "SB", idempotencyKey = Json.Key() })).BodyAsync()).GetProperty("code").GetString());

        // A month later: part payment goes to interest first
        await MoveToAsync(manager, "2026-11-30");
        var dues = (await (await cashier.GetAsync($"/api/dl/{id}")).BodyAsync()).GetProperty("dues");
        var interest = Dec(dues.GetProperty("interest"));
        Assert.Equal(Math.Round(15000m * (fdRate + 2) / 100m * 31 / 365m, 2, MidpointRounding.AwayFromZero), interest);
        var paid = await (await cashier.PostAsJsonAsync($"/api/dl/{id}/pay", new { amount = "5000", via = "CASH", idempotencyKey = Json.Key() })).BodyAsync();
        Assert.Equal(interest, Dec(paid.GetProperty("interest")));
        Assert.Equal(15000m - (5000m - interest), Dec(paid.GetProperty("outstanding")));

        // The lien: closing the FD pays the loan off first, and the member gets the rest
        var lien = await (await manager.GetAsync($"/api/dl/lien/{fdNo}")).BodyAsync();
        var toSettle = Dec(lien.GetProperty("toSettle"));
        var quoteClose = await (await manager.GetAsync($"/api/fd/{fdNo}/closure")).BodyAsync();
        var fdPayable = Dec(quoteClose.GetProperty("payable"));
        var sbBefore = await BalanceAsync(manager, "SB-KLD-000001");
        var closed = await (await manager.PostAsJsonAsync($"/api/fd/{fdNo}/close", new { to = "SB", idempotencyKey = Json.Key() })).BodyAsync();
        Assert.Equal(fdPayable - toSettle, Dec(closed.GetProperty("payable")));
        Assert.Equal(sbBefore + fdPayable - toSettle, await BalanceAsync(manager, "SB-KLD-000001"));
        var after = await (await manager.GetAsync($"/api/dl/{id}")).BodyAsync();
        Assert.Equal("CLOSED", after.GetProperty("status").GetString());
        Assert.Equal("DEPOSIT", after.GetProperty("closedBy").GetString());
        Assert.Equal(HttpStatusCode.NoContent, (await manager.GetAsync($"/api/dl/lien/{fdNo}")).StatusCode);
    }

    [Fact]
    public async Task A_loan_against_an_RD_is_repaid_by_the_member()
    {
        var cashier = await api.LoginAsync("cashier1");
        var manager = await api.LoginAsync("manager1");
        var rd = await (await cashier.PostAsJsonAsync("/api/rd", new { memberId = 2, schemeCode = "RD24", instalment = 5000, source = "CASH", idempotencyKey = Json.Key() })).BodyAsync();
        var rdNo = rd.GetProperty("accountNo").GetString()!;
        (await cashier.PostAsJsonAsync($"/api/rd/{rdNo}/pay", new { count = 3, via = "CASH", waiveFine = false, idempotencyKey = Json.Key() })).EnsureSuccessStatusCode();
        var quote = await (await manager.GetAsync($"/api/dl/quote?deposit={rdNo}")).BodyAsync();
        Assert.Equal(18000m, Dec(quote.GetProperty("eligible")));                       // 90% of ₹20,000 paid in
        var loan = await (await manager.PostAsJsonAsync("/api/dl", new { depositAccountNo = rdNo, amount = 10000, disburseTo = "SB", idempotencyKey = Json.Key() })).BodyAsync();
        var id = loan.GetProperty("id").GetInt64();
        var closing = Dec(loan.GetProperty("closingDues").GetProperty("total"));
        Assert.Equal(10000m, closing);                                                   // no interest on the same day
        var closed = await (await cashier.PostAsJsonAsync($"/api/dl/{id}/close", new { via = "CASH", idempotencyKey = Json.Key() })).BodyAsync();
        Assert.True(closed.GetProperty("closed").GetBoolean());
        var list = await (await manager.GetAsync("/api/dl?view=CLOSED")).BodyAsync();
        Assert.Contains(list.GetProperty("items").EnumerateArray(), i => i.GetProperty("id").GetInt64() == id && i.GetProperty("closedBy").GetString() == "REPAID");
        var tb = await (await manager.GetAsync("/api/reports/trial-balance")).BodyAsync();
        Assert.Equal(Dec(tb.GetProperty("totalDebit")), Dec(tb.GetProperty("totalCredit")));
    }
}

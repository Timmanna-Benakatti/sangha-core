using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Sangha.Tests;

public sealed class ChequeFixture : ApiFixture { protected override string Code => "test-cheques"; }

public sealed class ChequeTests(ChequeFixture api) : IClassFixture<ChequeFixture>
{
    private static decimal Dec(JsonElement e) => decimal.Parse(e.ValueKind == JsonValueKind.String ? e.GetString()! : e.GetRawText(), CultureInfo.InvariantCulture);

    private static async Task<decimal> BalanceAsync(HttpClient c, string accountNo) =>
        Dec((await (await c.GetAsync($"/api/accounts/{accountNo}")).BodyAsync()).GetProperty("balance"));

    private static object Cheque(string no, DateOnly date, decimal amount, string purpose = "LOAN_CLOSE") => new
    {
        memberId = 1, purpose, forAccountNo = (string?)null, chequeNo = no, chequeDate = date.ToString("yyyy-MM-dd"), draweeBank = "Axis Bank, Bagalkot",
        drawerName = (string?)null, amount, notes = (string?)null, idempotencyKey = Json.Key(),
    };

    [Fact]
    public async Task A_cheque_is_acknowledged_sent_to_the_bank_and_credited_to_savings_only_when_cleared()
    {
        var clerk = await api.LoginAsync("clerk1");
        var manager = await api.LoginAsync("manager1");
        var session = await (await clerk.GetAsync("/api/session")).BodyAsync();
        var day = DateOnly.Parse(session.GetProperty("day").GetProperty("businessDate").GetString()!, CultureInfo.InvariantCulture);
        var banks = await (await clerk.GetAsync("/api/cheques/banks")).BodyAsync();
        Assert.Contains(banks.EnumerateArray(), b => b.GetProperty("code").GetString() == "3201");
        var before = await BalanceAsync(clerk, "SB-KLD-000001");

        // Received: an acknowledgement only, nothing posted
        var c = await (await clerk.PostAsJsonAsync("/api/cheques", Cheque("123456", day, 5000))).BodyAsync();
        var id = c.GetProperty("id").GetInt64();
        Assert.Equal("RECEIVED", c.GetProperty("status").GetString());
        Assert.Equal("SB-KLD-000001", c.GetProperty("sbAccountNo").GetString());
        Assert.Equal(before, await BalanceAsync(clerk, "SB-KLD-000001"));

        // The same cheque twice, a stale cheque, a wrong number
        Assert.Equal("CHEQUE_DUPLICATE", await (await clerk.PostAsJsonAsync("/api/cheques", Cheque("123456", day, 5000))).CodeAsync());
        Assert.Equal("CHEQUE_STALE", await (await clerk.PostAsJsonAsync("/api/cheques", Cheque("111111", day.AddMonths(-3), 100))).CodeAsync());
        Assert.Equal("VALIDATION", await (await clerk.PostAsJsonAsync("/api/cheques", Cheque("12345", day, 100))).CodeAsync());

        // Sent to the bank; still nothing posted. A clerk cannot mark it cleared.
        Assert.Equal("DEPOSITED", (await (await clerk.PostAsJsonAsync($"/api/cheques/{id}/deposit", new { bankGl = "3201" })).BodyAsync()).GetProperty("status").GetString());
        Assert.Equal(before, await BalanceAsync(clerk, "SB-KLD-000001"));
        Assert.Equal(HttpStatusCode.Forbidden, (await clerk.PostAsJsonAsync($"/api/cheques/{id}/clear", new { idempotencyKey = Json.Key() })).StatusCode);

        // Cleared: bank debited, member's savings credited; asking twice changes nothing
        var key = Json.Key();
        var cleared = await (await manager.PostAsJsonAsync($"/api/cheques/{id}/clear", new { idempotencyKey = key })).BodyAsync();
        Assert.Equal("CLEARED", cleared.GetProperty("status").GetString());
        Assert.False(string.IsNullOrEmpty(cleared.GetProperty("voucherNo").GetString()));
        Assert.Equal(before + 5000, await BalanceAsync(clerk, "SB-KLD-000001"));
        Assert.Equal(HttpStatusCode.OK, (await manager.PostAsJsonAsync($"/api/cheques/{id}/clear", new { idempotencyKey = Json.Key() })).StatusCode);
        Assert.Equal(before + 5000, await BalanceAsync(clerk, "SB-KLD-000001"));
        var voucher = await (await manager.GetAsync($"/api/vouchers/{cleared.GetProperty("voucherId").GetInt64()}")).BodyAsync();
        Assert.Contains(voucher.GetProperty("lines").EnumerateArray(), l => l.GetProperty("glCode").GetString() == "3201" && Dec(l.GetProperty("debit")) == 5000);

        // A cheque that comes back unpaid: nothing credited, a return charge taken from savings
        var b = await (await clerk.PostAsJsonAsync("/api/cheques", Cheque("654321", day, 2000, "SAVINGS"))).BodyAsync();
        var bid = b.GetProperty("id").GetInt64();
        Assert.Equal("CHEQUE_NOT_AT_BANK", await (await manager.PostAsJsonAsync($"/api/cheques/{bid}/bounce", new { reason = "Funds insufficient", charge = 0, chargeFrom = (string?)null, idempotencyKey = Json.Key() })).CodeAsync());
        await clerk.PostAsJsonAsync($"/api/cheques/{bid}/deposit", new { bankGl = "3201" });
        var bounced = await (await manager.PostAsJsonAsync($"/api/cheques/{bid}/bounce", new { reason = "Funds insufficient", charge = 150, chargeFrom = "SB", idempotencyKey = Json.Key() })).BodyAsync();
        Assert.Equal("BOUNCED", bounced.GetProperty("status").GetString());
        Assert.Equal(150m, Dec(bounced.GetProperty("bounceCharge")));
        Assert.Equal(before + 5000 - 150, await BalanceAsync(clerk, "SB-KLD-000001"));
        Assert.Equal("CHEQUE_NOT_AT_BANK", await (await manager.PostAsJsonAsync($"/api/cheques/{bid}/clear", new { idempotencyKey = Json.Key() })).CodeAsync());

        // A post-dated cheque waits in the office until its date; one handed back is closed without posting
        var p = await (await clerk.PostAsJsonAsync("/api/cheques", Cheque("777777", day.AddDays(10), 900))).BodyAsync();
        var pid = p.GetProperty("id").GetInt64();
        Assert.True(p.GetProperty("postDated").GetBoolean());
        Assert.Equal("CHEQUE_POST_DATED", await (await clerk.PostAsJsonAsync($"/api/cheques/{pid}/deposit", new { bankGl = "3201" })).CodeAsync());
        Assert.Equal("RETURNED", (await (await clerk.PostAsJsonAsync($"/api/cheques/{pid}/return", new { reason = "Member paid in cash" })).BodyAsync()).GetProperty("status").GetString());

        var list = await (await clerk.GetAsync("/api/cheques")).BodyAsync();
        Assert.Equal(1, list.GetProperty("cleared").GetInt32());
        Assert.Equal(1, list.GetProperty("bounced").GetInt32());
        Assert.Equal(0, list.GetProperty("inHand").GetInt32());
        Assert.Equal(3, list.GetProperty("items").GetArrayLength());
    }
}

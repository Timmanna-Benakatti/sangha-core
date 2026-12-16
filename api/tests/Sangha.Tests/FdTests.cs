using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Sangha.Tests;

/// <summary>Fixed deposits from opening to closure, with the money checked in the books.</summary>
public sealed class FdTests(FdFixture api) : IClassFixture<FdFixture>
{
    private static decimal Dec(JsonElement e) => decimal.Parse(e.ValueKind == JsonValueKind.String ? e.GetString()! : e.GetRawText(), System.Globalization.CultureInfo.InvariantCulture);

    private async Task<decimal> BalanceAsync(HttpClient c, string accountNo) => Dec((await (await c.GetAsync($"/api/accounts/{accountNo}")).BodyAsync()).GetProperty("balance"));

    private static object Open(long memberId, string scheme, string amount, string source, int? months = null, int? days = null) =>
        new { memberId, schemeCode = scheme, amount, months, days, source, payoutAccountNo = (string?)null, idempotencyKey = Json.Key() };

    [Fact]
    public async Task An_FD_runs_its_whole_life_and_the_books_follow()
    {
        var cashier = await api.LoginAsync("cashier1");
        var manager = await api.LoginAsync("manager1");

        // Lakshmi gets the women's premium; no premium is added twice
        var quote = await (await cashier.PostAsJsonAsync("/api/fd/quote", new { memberId = 2, schemeCode = "REG", amount = "100000.00", months = 12 })).BodyAsync();
        Assert.Equal(8.25m, Dec(quote.GetProperty("rate")));
        Assert.Equal("WOMEN", quote.GetProperty("premiumKind").GetString());
        Assert.Equal(DateOnly.Parse("2027-10-30"), DateOnly.Parse(quote.GetProperty("maturityDate").GetString()!));

        // Scheme limits and savings minimum balance hold
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await cashier.PostAsJsonAsync("/api/fd", Open(1, "SS555", "5000.00", "CASH"))).StatusCode);
        Assert.Equal("MIN_BALANCE", (await (await cashier.PostAsJsonAsync("/api/fd", Open(1, "ST180", "4800.00", "SB", days: 120))).BodyAsync()).GetProperty("code").GetString());

        // Opened from cash: the drawer goes up, the FD ledger holds the principal
        var drawerBefore = Dec((await (await cashier.GetAsync("/api/teller/drawer")).BodyAsync()).GetProperty("balance"));
        var fd = await (await cashier.PostAsJsonAsync("/api/fd", Open(1, "SS555", "20000.00", "CASH"))).BodyAsync();
        var fdNo = fd.GetProperty("accountNo").GetString()!;
        Assert.StartsWith("FD-KLD-", fdNo);
        Assert.Equal(555, fd.GetProperty("tenureDays").GetInt32());
        Assert.Equal(20000m, await BalanceAsync(cashier, fdNo));
        Assert.Equal(drawerBefore + 20000m, Dec((await (await cashier.GetAsync("/api/teller/drawer")).BodyAsync()).GetProperty("balance")));

        // Monthly income needs a savings account for the interest
        var mis = await (await cashier.PostAsJsonAsync("/api/fd", Open(3, "MIS", "25000.00", "CASH", months: 24))).BodyAsync();
        var misNo = mis.GetProperty("accountNo").GetString()!;
        Assert.Equal("SB-KLD-000003", mis.GetProperty("payoutAccountNo").GetString());
        var shortFd = await (await cashier.PostAsJsonAsync("/api/fd", Open(2, "ST180", "10000.00", "CASH", days: 91))).BodyAsync();
        var shortNo = shortFd.GetProperty("accountNo").GetString()!;

        // A month later the monthly interest falls due and goes to savings
        await api.HandOverAllCashAsync();
        Assert.Equal(HttpStatusCode.OK, (await manager.PostAsync("/api/day/close", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await manager.PostAsJsonAsync("/api/day/open", new { businessDate = "2026-12-01" })).StatusCode);
        var due = await (await manager.GetAsync("/api/fd/payouts/due")).BodyAsync();
        Assert.Equal(161.46m, Dec(due.EnumerateArray().Single(d => d.GetProperty("accountNo").GetString() == misNo).GetProperty("amount")));
        var sbBefore = await BalanceAsync(manager, "SB-KLD-000003");
        Assert.Equal(HttpStatusCode.Forbidden, (await cashier.PostAsync("/api/fd/payouts/run", null)).StatusCode);
        var run = await (await manager.PostAsync("/api/fd/payouts/run", null)).BodyAsync();
        Assert.Equal(1, run.GetProperty("deposits").GetInt32());
        Assert.Equal(sbBefore + 161.46m, await BalanceAsync(manager, "SB-KLD-000003"));
        Assert.Equal(0, (await (await manager.PostAsync("/api/fd/payouts/run", null)).BodyAsync()).GetProperty("deposits").GetInt32());

        // Early closure: the cashier cannot; under 90 days it earns the savings rate, and interest already paid is taken back
        Assert.Equal(HttpStatusCode.Forbidden, (await cashier.PostAsJsonAsync($"/api/fd/{fdNo}/close", new { to = "SB", idempotencyKey = Json.Key() })).StatusCode);
        var misQuote = await (await manager.GetAsync($"/api/fd/{misNo}/closure")).BodyAsync();
        Assert.Equal("PREMATURE", misQuote.GetProperty("type").GetString());
        Assert.Equal("SAVINGS", misQuote.GetProperty("rateBasis").GetString());
        var earned = Math.Round(25000m * 0.04m * 32 / 365, 2, MidpointRounding.AwayFromZero);
        Assert.Equal(earned - 161.46m, Dec(misQuote.GetProperty("interestNow")));
        sbBefore = await BalanceAsync(manager, "SB-KLD-000003");
        var closed = await (await manager.PostAsJsonAsync($"/api/fd/{misNo}/close", new { to = "SB", idempotencyKey = Json.Key() })).BodyAsync();
        Assert.Equal(25000m + earned - 161.46m, Dec(closed.GetProperty("payable")));
        Assert.Equal(sbBefore + 25000m + earned - 161.46m, await BalanceAsync(manager, "SB-KLD-000003"));
        Assert.Equal("CLOSED", (await (await manager.GetAsync($"/api/fd/{misNo}")).BodyAsync()).GetProperty("status").GetString());

        // At maturity the short FD is renewed, principal and interest together, into a new FD
        await api.HandOverAllCashAsync();
        Assert.Equal(HttpStatusCode.OK, (await manager.PostAsync("/api/day/close", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await manager.PostAsJsonAsync("/api/day/open", new { businessDate = "2027-01-29" })).StatusCode);
        var shortQuote = await (await cashier.GetAsync($"/api/fd/{shortNo}/closure")).BodyAsync();
        Assert.Equal("MATURITY", shortQuote.GetProperty("type").GetString());
        var interest = Math.Round(10000m * 0.07m * 91 / 365, 2, MidpointRounding.AwayFromZero); // 6.75% + 0.25% women's premium
        Assert.Equal(10000m + interest, Dec(shortQuote.GetProperty("payable")));
        var renewed = await (await cashier.PostAsJsonAsync($"/api/fd/{shortNo}/close", new { to = "RENEW", renewSchemeCode = "REG", renewMonths = 12, idempotencyKey = Json.Key() })).BodyAsync();
        var newNo = renewed.GetProperty("newAccountNo").GetString()!;
        var newFd = await (await cashier.GetAsync($"/api/fd/{newNo}")).BodyAsync();
        Assert.Equal(10000m + interest, Dec(newFd.GetProperty("principal")));
        Assert.Equal(shortNo, newFd.GetProperty("renewedFrom").GetString());
        Assert.Equal(10000m + interest, await BalanceAsync(cashier, newNo));

        // The books still balance and every control ledger matches its accounts
        var tb = await (await manager.GetAsync("/api/reports/trial-balance")).BodyAsync();
        Assert.Equal(Dec(tb.GetProperty("totalDebit")), Dec(tb.GetProperty("totalCredit")));
        var list = await (await manager.GetAsync("/api/fd?view=ACTIVE")).BodyAsync();
        Assert.Equal(2, list.GetProperty("active").GetInt32());

        // The registers filter and total what they show
        Assert.Equal(2, list.GetProperty("count").GetInt32());
        Assert.Equal(20000m + 10000m + interest, Dec(list.GetProperty("totalPrincipal")));
        string[] Nos(JsonElement l) => l.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("accountNo").GetString()!).ToArray();
        var bySchemeList = await (await manager.GetAsync("/api/fd?view=ACTIVE&scheme=SS555")).BodyAsync();
        Assert.Equal([fdNo], Nos(bySchemeList));
        Assert.False(string.IsNullOrEmpty(bySchemeList.GetProperty("items")[0].GetProperty("openedBy").GetString()));
        Assert.Equal([newNo], Nos(await (await manager.GetAsync("/api/fd?view=ACTIVE&from=2027-01-01")).BodyAsync()));
        Assert.Equal([fdNo], Nos(await (await manager.GetAsync("/api/fd?view=RUNNING&mode=CUMULATIVE&q=" + fdNo)).BodyAsync()));
        Assert.Equal([newNo], Nos(await (await manager.GetAsync("/api/fd?view=SOON&days=365")).BodyAsync()));
        Assert.Empty(Nos(await (await manager.GetAsync("/api/fd?view=SOON")).BodyAsync()));
        var early = (await (await manager.GetAsync("/api/fd?view=PREMATURE")).BodyAsync());
        Assert.Equal([misNo], Nos(early));
        var earlyRow = early.GetProperty("items")[0];
        Assert.Equal(25000m + earned - 161.46m, Dec(earlyRow.GetProperty("paidAtClosure")));
        Assert.Equal("SB", earlyRow.GetProperty("paidVia").GetString());
        Assert.Equal("SB-KLD-000003", earlyRow.GetProperty("paidToAccountNo").GetString());
        Assert.False(string.IsNullOrEmpty(earlyRow.GetProperty("closedBy").GetString()));
        Assert.Equal(JsonValueKind.Null, bySchemeList.GetProperty("items")[0].GetProperty("paidVia").ValueKind);
        Assert.Equal([shortNo], Nos(await (await manager.GetAsync("/api/fd?view=PAID")).BodyAsync()));
        var cashierId = list.GetProperty("makers").EnumerateArray().Single(m => m.GetProperty("name").GetString() == bySchemeList.GetProperty("items")[0].GetProperty("openedBy").GetString()).GetProperty("id").GetInt64();
        Assert.Equal(4, (await (await manager.GetAsync($"/api/fd?view=ALL&openedBy={cashierId}")).BodyAsync()).GetProperty("count").GetInt32());

        // The payout log reads every interest payment back from the vouchers
        var log = await (await manager.GetAsync("/api/fd/payouts/log?from=2026-10-01&to=2027-01-31")).BodyAsync();
        Assert.Equal(3, log.GetProperty("count").GetInt32());
        Assert.Equal(earned + interest, Dec(log.GetProperty("total")));
        var periodic = (await (await manager.GetAsync("/api/fd/payouts/log?from=2026-10-01&to=2027-01-31&kind=PERIODIC")).BodyAsync()).GetProperty("items").EnumerateArray().Single();
        Assert.Equal(misNo, periodic.GetProperty("accountNo").GetString());
        Assert.Equal(161.46m, Dec(periodic.GetProperty("amount")));
        Assert.Equal("SB-KLD-000003", periodic.GetProperty("paidTo").GetString());
        Assert.Equal("SB", periodic.GetProperty("paidVia").GetString());
        var renewal = log.GetProperty("items").EnumerateArray().Single(i => i.GetProperty("kind").GetString() == "RENEWAL");
        Assert.Equal(shortNo, renewal.GetProperty("accountNo").GetString());
        Assert.Equal("FD", renewal.GetProperty("paidVia").GetString());
        Assert.Equal(earned - 161.46m, Dec(log.GetProperty("items").EnumerateArray().Single(i => i.GetProperty("kind").GetString() == "PREMATURE").GetProperty("amount")));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await manager.GetAsync("/api/fd/payouts/log?from=2027-02-01&to=2027-01-01")).StatusCode);

        // Each FD shows who opened it, how it was paid for, and every voucher in its life
        static string[] Kinds(JsonElement v) => v.GetProperty("transactions").EnumerateArray().Select(x => x.GetProperty("kind").GetString()!).ToArray();
        var misView = await (await manager.GetAsync($"/api/fd/{misNo}")).BodyAsync();
        Assert.Equal("CASH", misView.GetProperty("paidVia").GetString());
        Assert.False(string.IsNullOrEmpty(misView.GetProperty("openedBy").GetString()));
        Assert.Equal(["DEPOSIT", "INTEREST", "CLOSURE"], Kinds(misView));
        var misTx = misView.GetProperty("transactions").EnumerateArray().ToArray();
        Assert.Equal(25000m, Dec(misTx[0].GetProperty("principal")));
        Assert.Equal(161.46m, Dec(misTx[1].GetProperty("interest")));
        Assert.Equal("SB-KLD-000003", misTx[1].GetProperty("viaAccountNo").GetString());
        Assert.Equal(-25000m, Dec(misTx[2].GetProperty("principal")));
        Assert.Equal(earned - 161.46m, Dec(misTx[2].GetProperty("interest")));
        var shortView = await (await manager.GetAsync($"/api/fd/{shortNo}")).BodyAsync();
        Assert.Equal(["DEPOSIT", "RENEWAL"], Kinds(shortView));
        Assert.Equal(newNo, shortView.GetProperty("transactions")[1].GetProperty("viaAccountNo").GetString());
        var newView = await (await manager.GetAsync($"/api/fd/{newNo}")).BodyAsync();
        Assert.Equal(["DEPOSIT"], Kinds(newView));
        Assert.Equal("FD", newView.GetProperty("paidVia").GetString());
        Assert.Equal(shortNo, newView.GetProperty("paidFromAccountNo").GetString());
    }

    [Fact]
    public async Task Managers_keep_the_rate_card()
    {
        var manager = await api.LoginAsync("manager1");
        var schemes = await (await manager.GetAsync("/api/fd/schemes")).BodyAsync();
        var ss = schemes.EnumerateArray().Single(s => s.GetProperty("code").GetString() == "SS555");
        var body = JsonSerializer.Deserialize<Dictionary<string, object?>>(ss.GetRawText())!;
        body["rate"] = "8.75";
        Assert.Equal(8.75m, Dec((await (await manager.PutAsJsonAsync("/api/fd/schemes/SS555", body)).BodyAsync()).GetProperty("rate")));
        body["rate"] = "45";
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await manager.PutAsJsonAsync("/api/fd/schemes/SS555", body)).StatusCode);
        var clerk = await api.LoginAsync("clerk1");
        body["rate"] = "9";
        Assert.Equal(HttpStatusCode.Forbidden, (await clerk.PutAsJsonAsync("/api/fd/schemes/SS555", body)).StatusCode);
    }
}

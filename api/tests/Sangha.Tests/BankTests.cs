using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Sangha.Tests;

public sealed class BankFixture : ApiFixture { protected override string Code => "test-bank"; }

/// <summary>
/// Bank payments in simulation: members' bank accounts checked by penny drop, payments out from savings with a second
/// person's approval, failures put back, money in by virtual account number, and the statement matched (cheques cleared).
/// </summary>
public sealed class BankTests(BankFixture api) : IClassFixture<BankFixture>
{
    private static decimal Dec(JsonElement e, string name) => decimal.Parse(e.GetProperty(name).GetRawText().Trim('"'), CultureInfo.InvariantCulture);

    private static async Task<decimal> BalanceAsync(HttpClient c, string account) => Dec(await (await c.GetAsync($"/api/accounts/{account}")).BodyAsync(), "balance");

    private static async Task<JsonElement> RefreshAsync(HttpClient c) => await (await c.PostAsync("/api/bank/refresh", null)).BodyAsync();

    [Fact]
    public async Task Payments_out_and_money_in_through_the_bank_in_simulation()
    {
        var admin = await api.LoginAsync("admin");
        var clerk = await api.LoginAsync("clerk1");
        var manager = await api.LoginAsync("manager1");

        // ---- settings: off to start; live refused until the bank's specifications exist; simulation with ICICI
        var settings = await (await admin.GetAsync("/api/bank/settings")).BodyAsync();
        Assert.Equal("OFF", settings.GetProperty("mode").GetString());
        object Settings(string mode, decimal perPayment = 200000) => new
        {
            mode, provider = "ICICI", bankGl = "3203", accountNo = "000405012345", ifsc = "ICIC0000004", vanPrefix = "SDGS",
            perPaymentLimit = perPayment, dailyLimit = 1000000m, clientId = (string?)null, clientSecret = (string?)null, apiBaseUrl = (string?)null,
        };
        Assert.Equal("BANK_NOT_READY", await (await admin.PutAsJsonAsync("/api/bank/settings", Settings("LIVE"))).CodeAsync());
        Assert.Equal(HttpStatusCode.Forbidden, (await clerk.PutAsJsonAsync("/api/bank/settings", Settings("SIMULATE"))).StatusCode);
        settings = await (await admin.PutAsJsonAsync("/api/bank/settings", Settings("SIMULATE"))).BodyAsync();
        Assert.Equal("SIMULATE", settings.GetProperty("mode").GetString());
        var secret = settings.GetProperty("hookSecret").GetString()!;

        var sbNo = "SB-KLD-000002";
        var memberId = (await (await clerk.GetAsync($"/api/accounts/{sbNo}")).BodyAsync()).GetProperty("memberId").GetInt64();
        var memberName = (await (await clerk.GetAsync($"/api/members/{memberId}")).BodyAsync()).GetProperty("nameEn").GetString()!;

        // ---- the member's own bank account, checked by penny drop
        async Task<JsonElement> AddAsync(string account, string? name = null) =>
            await (await clerk.PostAsJsonAsync($"/api/members/{memberId}/bank-accounts", new { accountNo = account, ifsc = "SBIN0001234", holderName = name ?? memberName, bankName = "SBI Bagalkot" })).BodyAsync();
        var good = await AddAsync("123456789012");
        Assert.Equal("UNVERIFIED", good.GetProperty("status").GetString());
        var goodId = good.GetProperty("id").GetInt64();

        // Not verified: no payment can be prepared to it
        object Pay(long acct, decimal amount) => new { memberId, bankAccountId = acct, amount, purpose = "SAVINGS", narration = "test", idempotencyKey = Json.Key() };
        Assert.Equal("BANK_ACCOUNT_NOT_VERIFIED", await (await clerk.PostAsJsonAsync("/api/bank/payments", Pay(goodId, 1000m))).CodeAsync());
        Assert.Equal("VERIFIED", (await (await clerk.PostAsync($"/api/bank-accounts/{goodId}/verify", null)).BodyAsync()).GetProperty("status").GetString());

        // A name the bank shows differently waits for a manager; a missing account is marked invalid
        var other = (await AddAsync("555566662222")).GetProperty("id").GetInt64();
        var otherChecked = await (await clerk.PostAsync($"/api/bank-accounts/{other}/verify", null)).BodyAsync();
        Assert.Equal("MISMATCH", otherChecked.GetProperty("status").GetString());
        Assert.Equal("R K NAIK", otherChecked.GetProperty("nameAtBank").GetString());
        Assert.Equal(HttpStatusCode.Forbidden, (await clerk.PostAsync($"/api/bank-accounts/{other}/accept-name", null)).StatusCode);
        Assert.Equal("VERIFIED", (await (await manager.PostAsync($"/api/bank-accounts/{other}/accept-name", null)).BodyAsync()).GetProperty("status").GetString());
        var missing = (await AddAsync("777788881111")).GetProperty("id").GetInt64();
        Assert.Equal("INVALID", (await (await clerk.PostAsync($"/api/bank-accounts/{missing}/verify", null)).BodyAsync()).GetProperty("status").GetString());
        Assert.Equal("BANK_ACCOUNT_EXISTS", await (await clerk.PostAsJsonAsync($"/api/members/{memberId}/bank-accounts",
            new { accountNo = "123456789012", ifsc = "SBIN0001234", holderName = memberName, bankName = "SBI" })).CodeAsync());

        // ---- a payment: prepared by the clerk (nothing posted), approved by the manager (money leaves savings), then paid
        await clerk.PostAsJsonAsync($"/api/accounts/{sbNo}/deposits", new { amount = "20000.00", idempotencyKey = Json.Key() });
        var before = await BalanceAsync(clerk, sbNo);
        var prepared = await (await clerk.PostAsJsonAsync("/api/bank/payments", Pay(goodId, 1000m))).BodyAsync();
        Assert.Equal("PREPARED", prepared.GetProperty("status").GetString());
        var payId = prepared.GetProperty("id").GetInt64();
        Assert.Equal(before, await BalanceAsync(clerk, sbNo));

        Assert.Equal(HttpStatusCode.Forbidden, (await clerk.PostAsync($"/api/bank/payments/{payId}/approve", null)).StatusCode);
        var own = (await (await manager.PostAsJsonAsync("/api/bank/payments", Pay(goodId, 10m))).BodyAsync()).GetProperty("id").GetInt64();
        Assert.Equal("SAME_PERSON", await (await manager.PostAsync($"/api/bank/payments/{own}/approve", null)).CodeAsync());
        Assert.Equal("CANCELLED", (await (await manager.PostAsync($"/api/bank/payments/{own}/cancel", null)).BodyAsync()).GetProperty("status").GetString());

        var sent = await (await manager.PostAsync($"/api/bank/payments/{payId}/approve", null)).BodyAsync();
        Assert.Equal("SENT", sent.GetProperty("status").GetString());
        Assert.Equal("IMPS", sent.GetProperty("mode").GetString());
        Assert.StartsWith("ICICIMPS", sent.GetProperty("bankRef").GetString());
        Assert.False(string.IsNullOrEmpty(sent.GetProperty("voucherNo").GetString()));
        Assert.Equal(before - 1000m, await BalanceAsync(clerk, sbNo));
        Assert.Equal("PAYMENT_NOT_PREPARED", await (await manager.PostAsync($"/api/bank/payments/{payId}/approve", null)).CodeAsync());

        // Still at the bank until it settles; then paid with a UTR
        await RefreshAsync(clerk);
        Assert.Equal("SENT", (await (await clerk.GetAsync($"/api/bank/payments/{payId}")).BodyAsync()).GetProperty("status").GetString());
        await Task.Delay(3200);
        Assert.Equal(1, (await RefreshAsync(clerk)).GetProperty("paid").GetInt32());
        var paid = await (await clerk.GetAsync($"/api/bank/payments/{payId}")).BodyAsync();
        Assert.Equal("PAID", paid.GetProperty("status").GetString());
        Assert.StartsWith("ICIC", paid.GetProperty("utr").GetString());

        // ---- a payment that fails: the money goes back to savings
        var closed = (await AddAsync("444455550000")).GetProperty("id").GetInt64();
        await clerk.PostAsync($"/api/bank-accounts/{closed}/verify", null);
        var failing = (await (await clerk.PostAsJsonAsync("/api/bank/payments", Pay(closed, 500m))).BodyAsync()).GetProperty("id").GetInt64();
        var mid = await BalanceAsync(clerk, sbNo);
        await manager.PostAsync($"/api/bank/payments/{failing}/approve", null);
        Assert.Equal(mid - 500m, await BalanceAsync(clerk, sbNo));
        await Task.Delay(3200);
        Assert.Equal(1, (await RefreshAsync(clerk)).GetProperty("failed").GetInt32());
        var failed = await (await clerk.GetAsync($"/api/bank/payments/{failing}")).BodyAsync();
        Assert.Equal("FAILED", failed.GetProperty("status").GetString());
        Assert.Equal("Beneficiary account closed", failed.GetProperty("failureReason").GetString());
        Assert.False(string.IsNullOrEmpty(failed.GetProperty("reversalVoucherNo").GetString()));
        Assert.Equal(mid, await BalanceAsync(clerk, sbNo));

        // ---- limits and balances
        await admin.PutAsJsonAsync("/api/bank/settings", Settings("SIMULATE", perPayment: 2000m));
        Assert.Equal("OVER_LIMIT", await (await clerk.PostAsJsonAsync("/api/bank/payments", Pay(goodId, 3000m))).CodeAsync());
        await admin.PutAsJsonAsync("/api/bank/settings", Settings("SIMULATE"));
        Assert.Equal("MIN_BALANCE", await (await clerk.PostAsJsonAsync("/api/bank/payments", Pay(goodId, 190000m))).CodeAsync());

        // ---- money in: the member's virtual account number; the bank asks first, then tells us
        var info = await (await clerk.GetAsync($"/api/members/{memberId}/bank-accounts")).BodyAsync();
        var van = info.GetProperty("van").GetString()!;
        Assert.Equal("SDGS" + memberId.ToString("D8", CultureInfo.InvariantCulture), van);
        var anon = api.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anon.PostAsJsonAsync("/api/bank/hooks/test-bank/validate", new { van, amount = 750m })).StatusCode);
        anon.DefaultRequestHeaders.Add("X-Bank-Secret", secret);
        Assert.True((await (await anon.PostAsJsonAsync("/api/bank/hooks/test-bank/validate", new { van, amount = 750m })).BodyAsync()).GetProperty("valid").GetBoolean());
        Assert.False((await (await anon.PostAsJsonAsync("/api/bank/hooks/test-bank/validate", new { van = "SDGS99999999", amount = 750m })).BodyAsync()).GetProperty("valid").GetBoolean());

        var preIn = await BalanceAsync(clerk, sbNo);
        var notice = new { utr = "ICIC000111222333", van, amount = 750m, mode = "UPI", payerName = memberName, payerAccount = "123456789012", payerIfsc = "SBIN0001234" };
        var credit = await (await anon.PostAsJsonAsync("/api/bank/hooks/test-bank/credit", notice)).BodyAsync();
        Assert.Equal("CREDITED", credit.GetProperty("status").GetString());
        Assert.Equal(preIn + 750m, await BalanceAsync(clerk, sbNo));
        // The same UTR told twice is one credit
        Assert.Equal(credit.GetProperty("id").GetInt64(), (await (await anon.PostAsJsonAsync("/api/bank/hooks/test-bank/credit", notice)).BodyAsync()).GetProperty("id").GetInt64());
        Assert.Equal(preIn + 750m, await BalanceAsync(clerk, sbNo));

        // Money for a number that is not ours waits; the manager places it with the right member
        var stray = await (await anon.PostAsJsonAsync("/api/bank/hooks/test-bank/credit",
            new { utr = "ICIC000999888777", van = "SDGS12345678", amount = 300m, mode = "NEFT", payerName = "UNKNOWN", payerAccount = (string?)null, payerIfsc = (string?)null })).BodyAsync();
        Assert.Equal("UNMATCHED", stray.GetProperty("status").GetString());
        var strayId = stray.GetProperty("id").GetInt64();
        Assert.Equal(HttpStatusCode.Forbidden, (await clerk.PostAsJsonAsync($"/api/bank/inward/{strayId}/place", new { memberId, idempotencyKey = Json.Key() })).StatusCode);
        var placed = await (await manager.PostAsJsonAsync($"/api/bank/inward/{strayId}/place", new { memberId, idempotencyKey = Json.Key() })).BodyAsync();
        Assert.Equal("PLACED", placed.GetProperty("status").GetString());
        Assert.Equal(preIn + 1050m, await BalanceAsync(clerk, sbNo));

        // The practice button makes a credit through the same steps
        var sim = await (await clerk.PostAsJsonAsync("/api/bank/simulate/credit", new { van, amount = 250m, mode = "UPI", payerName = (string?)null })).BodyAsync();
        Assert.True(sim.GetProperty("accepted").GetBoolean());
        Assert.Equal(preIn + 1300m, await BalanceAsync(clerk, sbNo));

        // ---- statement: payments and credits matched by reference, a cheque paid into this bank cleared, charges posted
        var cheque = await (await clerk.PostAsJsonAsync("/api/cheques", new
        {
            memberId, purpose = "SAVINGS", forAccountNo = (string?)null, chequeNo = "004521", chequeDate = "2026-10-30",
            draweeBank = "Canara Bank, Bilagi", drawerName = (string?)null, amount = 2000m, notes = (string?)null, idempotencyKey = Json.Key(),
        })).BodyAsync();
        var chequeId = cheque.GetProperty("id").GetInt64();
        await clerk.PostAsJsonAsync($"/api/cheques/{chequeId}/deposit", new { bankGl = "3203" });
        Assert.Equal(HttpStatusCode.Forbidden, (await clerk.PostAsync("/api/bank/statement/fetch", null)).StatusCode);
        var fetched = await (await manager.PostAsync("/api/bank/statement/fetch", null)).BodyAsync();
        Assert.True(fetched.GetProperty("matched").GetInt32() >= 5);
        Assert.Equal(1, fetched.GetProperty("chequesCleared").GetInt32());
        Assert.Equal("CLEARED", (await (await clerk.GetAsync($"/api/cheques/{chequeId}")).BodyAsync()).GetProperty("status").GetString());
        // Fetching again adds nothing twice
        Assert.Equal(0, (await (await manager.PostAsync("/api/bank/statement/fetch", null)).BodyAsync()).GetProperty("fetched").GetInt32());

        var open = await (await manager.GetAsync("/api/bank/statement?show=open")).BodyAsync();
        var charge = open.GetProperty("items").EnumerateArray().Single(l => l.GetProperty("narration").GetString()!.Contains("charges"));
        var posted = await (await manager.PostAsJsonAsync($"/api/bank/statement/{charge.GetProperty("id").GetInt64()}/post", new { gl = "5408", idempotencyKey = Json.Key() })).BodyAsync();
        Assert.Equal("POSTED", posted.GetProperty("matchedKind").GetString());
        var statement = await (await manager.GetAsync("/api/bank/statement")).BodyAsync();
        Assert.Equal(0, statement.GetProperty("unmatched").GetInt32());

        // ---- the summary behind the menu badge
        var summary = await (await clerk.GetAsync("/api/bank/summary")).BodyAsync();
        Assert.Equal("SIMULATE", summary.GetProperty("mode").GetString());
        Assert.Equal(0, summary.GetProperty("toApprove").GetInt32());
    }
}

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Sangha.Tests;

/// <summary>Payment, receipt, transfer and journal vouchers; account heads and their ledgers.</summary>
public sealed class ManualVoucherTests(VouchersFixture api) : IClassFixture<VouchersFixture>
{
    private static decimal Dec(JsonElement e) => decimal.Parse(e.ValueKind == JsonValueKind.String ? e.GetString()! : e.GetRawText(), System.Globalization.CultureInfo.InvariantCulture);

    private static object Payment(string fund, string gl, string amount, string? mode = null) => new
    {
        kind = "PAYMENT", fund, paymentMode = mode, party = "Basavaraj Electricals", referenceNo = "INV-77",
        narration = "Office wiring repair", lines = new[] { new { glCode = gl, amount, note = "Wiring" } }, idempotencyKey = Json.Key(),
    };

    private async Task<decimal> FundBalanceAsync(HttpClient c, string key)
    {
        var o = await (await c.GetAsync("/api/vouchers/options")).BodyAsync();
        return Dec(o.GetProperty("funds").EnumerateArray().Single(f => f.GetProperty("key").GetString() == key).GetProperty("balance"));
    }

    [Fact]
    public async Task Cashier_cash_to_bank_waits_for_the_manager_then_moves_the_money()
    {
        var cashier = await api.LoginAsync("cashier1");
        var manager = await api.LoginAsync("manager1");
        await cashier.PostAsJsonAsync("/api/accounts/SB-KLD-000001/deposits", new { amount = "5000.00", idempotencyKey = Json.Key() });
        var drawerBefore = await FundBalanceAsync(cashier, "DRAWER");
        var bankBefore = await FundBalanceAsync(manager, "BANK:3201");

        var res = await cashier.PostAsJsonAsync("/api/vouchers", new
        {
            kind = "TRANSFER", fund = "DRAWER", toFund = "BANK:3201", amount = "3000.00", paymentMode = "OTHER",
            narration = "Cash remitted to DCC bank", idempotencyKey = Json.Key(),
        });
        var body = await res.BodyAsync();
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Equal("PENDING_APPROVAL", body.GetProperty("status").GetString());
        var requestId = body.GetProperty("requestId").GetInt64();

        var pending = await (await manager.GetAsync("/api/approvals")).BodyAsync();
        var item = pending.EnumerateArray().Single(a => a.GetProperty("id").GetInt64() == requestId);
        Assert.Equal("TRANSFER", item.GetProperty("voucherKind").GetString());
        Assert.Equal(2, item.GetProperty("lines").GetArrayLength());

        var approvedRes = await manager.PostAsync($"/api/approvals/{requestId}/approve", null);
        var approved = await approvedRes.BodyAsync();
        Assert.True(approvedRes.IsSuccessStatusCode, approved.ToString());
        var voucherId = approved.GetProperty("voucherId").GetInt64();
        Assert.Equal(drawerBefore - 3000, await FundBalanceAsync(cashier, "DRAWER"));
        Assert.Equal(bankBefore + 3000, await FundBalanceAsync(manager, "BANK:3201"));

        var voucher = await (await manager.GetAsync($"/api/vouchers/{voucherId}")).BodyAsync();
        Assert.True(voucher.TryGetProperty("eventCode", out _), voucher.ToString());
        Assert.Equal("JV_CONTRA", voucher.GetProperty("eventCode").GetString());
        Assert.Equal("Cashier", voucher.GetProperty("makerName").GetString());
        Assert.Equal("Manager", voucher.GetProperty("checkerName").GetString());
    }

    [Fact]
    public async Task Manager_payment_by_bank_posts_at_once_and_shows_in_both_ledgers()
    {
        var manager = await api.LoginAsync("manager1");
        var res = await manager.PostAsJsonAsync("/api/vouchers", Payment("BANK:3201", "5409", "1250.50", "CHEQUE"));
        var body = await res.BodyAsync();
        Assert.True(res.IsSuccessStatusCode, body.ToString());
        Assert.Equal("POSTED", body.GetProperty("status").GetString());
        var id = body.GetProperty("voucherId").GetInt64();

        var voucher = await (await manager.GetAsync($"/api/vouchers/{id}")).BodyAsync();
        Assert.Equal("Basavaraj Electricals", voucher.GetProperty("party").GetString());
        Assert.Equal("CHEQUE", voucher.GetProperty("paymentMode").GetString());
        Assert.Equal("Wiring", voucher.GetProperty("lines")[0].GetProperty("note").GetString());

        var ledger = await (await manager.GetAsync("/api/heads/5409/ledger")).BodyAsync();
        var line = ledger.GetProperty("lines").EnumerateArray().Last();
        Assert.Equal(1250.50m, Dec(line.GetProperty("debit")));
        Assert.Equal("Basavaraj Electricals", line.GetProperty("party").GetString());
        Assert.Equal(Dec(ledger.GetProperty("closing")), Dec(line.GetProperty("balance")));

        // A bank payment needs the mode; a cash one cannot overdraw the safe
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await manager.PostAsJsonAsync("/api/vouchers", Payment("BANK:3201", "5409", "10.00"))).StatusCode);
        var overdraw = await manager.PostAsJsonAsync("/api/vouchers", Payment("SAFE", "5409", "99999999.00"));
        Assert.Equal("INSUFFICIENT_BALANCE", (await overdraw.BodyAsync()).GetProperty("code").GetString());
    }

    [Fact]
    public async Task Journals_balance_never_move_cash_and_never_touch_member_ledgers()
    {
        var manager = await api.LoginAsync("manager1");
        object Journal(params object[] lines) => new { kind = "JOURNAL", narration = "Depreciation for the year", lines, idempotencyKey = Json.Key() };

        var ok = await manager.PostAsJsonAsync("/api/vouchers", Journal(new { glCode = "5601", debit = "800.00" }, new { glCode = "3607", credit = "800.00" }));
        Assert.Equal("POSTED", (await ok.BodyAsync()).GetProperty("status").GetString());

        var unbalanced = await manager.PostAsJsonAsync("/api/vouchers", Journal(new { glCode = "5601", debit = "800.00" }, new { glCode = "3607", credit = "700.00" }));
        Assert.Equal("UNBALANCED", (await unbalanced.BodyAsync()).GetProperty("code").GetString());
        var cash = await manager.PostAsJsonAsync("/api/vouchers", Journal(new { glCode = "5601", debit = "10.00" }, new { glCode = "3101", credit = "10.00" }));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, cash.StatusCode);
        var member = await manager.PostAsJsonAsync("/api/vouchers", Journal(new { glCode = "5601", debit = "10.00" }, new { glCode = "2101", credit = "10.00" }));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, member.StatusCode);
        var noText = await manager.PostAsJsonAsync("/api/vouchers", new { kind = "JOURNAL", narration = "", lines = new object[] { new { glCode = "5601", debit = "1.00" }, new { glCode = "3607", credit = "1.00" } }, idempotencyKey = Json.Key() });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, noText.StatusCode);
    }

    [Fact]
    public async Task Sangha_adds_its_own_bank_account_and_uses_it()
    {
        var manager = await api.LoginAsync("manager1");
        var res = await manager.PostAsJsonAsync("/api/heads", new { parentCode = "3200", nameEn = "ICICI Bank Bagalkot - current account 4521", nameKn = "ಐಸಿಐಸಿಐ ಬ್ಯಾಂಕ್ ಬಾಗಲಕೋಟೆ - ಚಾಲ್ತಿ ಖಾತೆ 4521" });
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var code = (await res.BodyAsync()).GetProperty("code").GetString()!;
        Assert.StartsWith("32", code);
        Assert.Equal("HEAD_EXISTS", (await (await manager.PostAsJsonAsync("/api/heads", new { parentCode = "3200", nameEn = "ICICI Bank Bagalkot - current account 4521" })).BodyAsync()).GetProperty("code").GetString());

        var options = await (await manager.GetAsync("/api/vouchers/options")).BodyAsync();
        Assert.Contains(options.GetProperty("funds").EnumerateArray(), f => f.GetProperty("key").GetString() == "BANK:" + code);

        var receipt = await manager.PostAsJsonAsync("/api/vouchers", new
        {
            kind = "RECEIPT", fund = "BANK:" + code, paymentMode = "NEFT", instrumentNo = "UTR123", narration = "Interest credited by the bank",
            lines = new[] { new { glCode = "4302", amount = "412.00" } }, idempotencyKey = Json.Key(),
        });
        Assert.Equal("POSTED", (await receipt.BodyAsync()).GetProperty("status").GetString());
        Assert.Equal("HEAD_HAS_BALANCE", (await (await manager.PutAsJsonAsync($"/api/heads/{code}", new { nameEn = "ICICI Bank Bagalkot - CA 4521", isActive = false })).BodyAsync()).GetProperty("code").GetString());
        Assert.Equal(HttpStatusCode.OK, (await manager.PutAsJsonAsync($"/api/heads/{code}", new { nameEn = "ICICI Bank Bagalkot - CA 4521", isActive = true })).StatusCode);

        // Cash and member deposits are kept by the software, and its own heads stay as shipped
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await manager.PostAsJsonAsync("/api/heads", new { parentCode = "3100", nameEn = "Petty cash box" })).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await manager.PostAsJsonAsync("/api/heads", new { parentCode = "2100", nameEn = "Special deposits" })).StatusCode);
        Assert.Equal("SYSTEM_HEAD", (await (await manager.PutAsJsonAsync("/api/heads/5401", new { nameEn = "Office rent", isActive = true })).BodyAsync()).GetProperty("code").GetString());

        var clerk = await api.LoginAsync("clerk1");
        Assert.Equal(HttpStatusCode.Forbidden, (await clerk.PostAsJsonAsync("/api/heads", new { parentCode = "5400", nameEn = "Water charges" })).StatusCode);
    }

    [Fact]
    public async Task Heads_roll_up_and_the_books_still_balance()
    {
        var manager = await api.LoginAsync("manager1");
        var heads = (await (await manager.GetAsync("/api/heads")).BodyAsync()).EnumerateArray().ToList();
        var assets = heads.Single(h => h.GetProperty("code").GetString() == "3");
        var children = heads.Where(h => h.GetProperty("parentCode").ValueKind == JsonValueKind.String && h.GetProperty("parentCode").GetString() == "3");
        Assert.Equal(Dec(assets.GetProperty("debit")), children.Sum(c => Dec(c.GetProperty("debit"))));
        Assert.True(heads.Single(h => h.GetProperty("code").GetString() == "5400").GetProperty("canAddUnder").GetBoolean());
        Assert.False(heads.Single(h => h.GetProperty("code").GetString() == "2100").GetProperty("canAddUnder").GetBoolean());

        var tb = await (await manager.GetAsync("/api/reports/trial-balance")).BodyAsync();
        Assert.Equal(Dec(tb.GetProperty("totalDebit")), Dec(tb.GetProperty("totalCredit")));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await manager.GetAsync("/api/heads/5400/ledger")).StatusCode);
    }
}

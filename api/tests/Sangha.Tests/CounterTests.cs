using System.Net;
using System.Net.Http.Json;

namespace Sangha.Tests;

public sealed class CounterTests(CounterFixture api) : IClassFixture<CounterFixture>
{
    private static async Task<decimal> BalanceAsync(HttpClient client, string accountNo) =>
        (await (await client.GetAsync($"/api/accounts/{accountNo}")).BodyAsync()).Money("balance");

    [Fact]
    public async Task Wrong_password_is_rejected()
    {
        var client = api.CreateClient();
        var res = await client.PostAsJsonAsync("/api/auth/login", new { sangha = api.SanghaCode, username = "cashier1", password = "wrong-password" });
        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
        Assert.Equal("INVALID_LOGIN", (await res.BodyAsync()).GetProperty("code").GetString());
    }

    [Fact]
    public async Task Unknown_sangha_is_rejected_like_a_wrong_password()
    {
        var client = api.CreateClient();
        var res = await client.PostAsJsonAsync("/api/auth/login", new { sangha = "no-such-sangha", username = "cashier1", password = ApiFixture.Password });
        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
    }

    [Fact]
    public async Task Calls_without_a_token_are_refused()
    {
        var res = await api.CreateClient().GetAsync("/api/session");
        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
    }

    [Fact]
    public async Task A_user_cannot_act_at_a_branch_where_they_have_no_role()
    {
        var cashier = await api.LoginAsync("cashier1", branchId: 2);
        var res = await cashier.GetAsync("/api/session");
        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
    }

    [Fact]
    public async Task Deposit_updates_balance_and_a_retry_posts_only_once()
    {
        var cashier = await api.LoginAsync("cashier1");
        var before = await BalanceAsync(cashier, "SB-KLD-000001");
        var key = Json.Key();

        var first = await (await cashier.PostAsJsonAsync("/api/accounts/SB-KLD-000001/deposits", new { amount = "1234.50", idempotencyKey = key })).BodyAsync();
        var retry = await (await cashier.PostAsJsonAsync("/api/accounts/SB-KLD-000001/deposits", new { amount = "1234.50", idempotencyKey = key })).BodyAsync();

        Assert.Equal("POSTED", first.GetProperty("status").GetString());
        Assert.Equal(first.GetProperty("voucherNo").GetString(), retry.GetProperty("voucherNo").GetString());
        Assert.Equal(before + 1234.50m, await BalanceAsync(cashier, "SB-KLD-000001"));
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-10.00")]
    [InlineData("10.005")]
    public async Task Invalid_amounts_are_rejected(string amount)
    {
        var cashier = await api.LoginAsync("cashier1");
        var res = await cashier.PostAsJsonAsync("/api/accounts/SB-KLD-000001/deposits", new { amount, idempotencyKey = Json.Key() });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, res.StatusCode);
        Assert.Equal("INVALID_AMOUNT", (await res.BodyAsync()).GetProperty("code").GetString());
    }

    [Fact]
    public async Task Withdrawal_cannot_break_the_minimum_balance()
    {
        var cashier = await api.LoginAsync("cashier1");
        var balance = await BalanceAsync(cashier, "SB-KLD-000003");
        var res = await cashier.PostAsJsonAsync("/api/accounts/SB-KLD-000003/withdrawals",
            new { amount = (balance - 499m).ToString("0.00"), idempotencyKey = Json.Key() });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, res.StatusCode);
        Assert.Equal("MIN_BALANCE", (await res.BodyAsync()).GetProperty("code").GetString());
    }

    [Fact]
    public async Task Large_withdrawal_waits_for_a_manager_and_cannot_be_approved_by_a_cashier()
    {
        var cashier = await api.LoginAsync("cashier1");
        var manager = await api.LoginAsync("manager1");
        await cashier.PostAsJsonAsync("/api/accounts/SB-KLD-000002/deposits", new { amount = "70000.00", idempotencyKey = Json.Key() });
        var before = await BalanceAsync(cashier, "SB-KLD-000002");

        var request = await (await cashier.PostAsJsonAsync("/api/accounts/SB-KLD-000002/withdrawals",
            new { amount = "60000.00", idempotencyKey = Json.Key() })).BodyAsync();
        Assert.Equal("PENDING_APPROVAL", request.GetProperty("status").GetString());
        Assert.Equal(before, await BalanceAsync(cashier, "SB-KLD-000002"));
        var id = request.GetProperty("approvalId").GetInt64();

        var byCashier = await cashier.PostAsync($"/api/approvals/{id}/approve", null);
        Assert.Equal(HttpStatusCode.Forbidden, byCashier.StatusCode);

        var approved = await (await manager.PostAsync($"/api/approvals/{id}/approve", null)).BodyAsync();
        Assert.Equal("POSTED", approved.GetProperty("status").GetString());
        Assert.Equal(before - 60000m, await BalanceAsync(cashier, "SB-KLD-000002"));

        var again = await manager.PostAsync($"/api/approvals/{id}/approve", null);
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
    }

    [Fact]
    public async Task Admission_opens_share_and_savings_accounts_in_one_voucher()
    {
        var clerk = await api.LoginAsync("clerk1");
        var res = await clerk.PostAsJsonAsync("/api/members", new
        {
            nameEn = "Shivappa",
            nameKn = "ಶಿವಪ್ಪ",
            gender = "M",
            phone = "9876543210",
            joinedOn = "2026-10-30",
            nominee = new { name = "Gowramma", relationship = "Wife" },
            shares = 12,
            savingsOpeningDeposit = "1500.00",
            idempotencyKey = Json.Key()
        });
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        var member = await res.BodyAsync();
        var accounts = member.GetProperty("accounts").EnumerateArray().ToList();
        Assert.Equal(1200m, accounts.Single(a => a.GetProperty("productKind").GetString() == "SHARE").Money("balance"));
        Assert.Equal(1500m, accounts.Single(a => a.GetProperty("productKind").GetString() == "SAVINGS").Money("balance"));

        var tb = await (await clerk.GetAsync("/api/reports/trial-balance")).BodyAsync();
        Assert.Equal(tb.Money("totalDebit"), tb.Money("totalCredit"));
    }

    [Fact]
    public async Task Admission_validates_phone_and_share_count()
    {
        var clerk = await api.LoginAsync("clerk1");
        var badPhone = await clerk.PostAsJsonAsync("/api/members", new { nameEn = "Test", phone = "12345", joinedOn = "2026-10-30", shares = 10, idempotencyKey = Json.Key() });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, badPhone.StatusCode);

        var tooFew = await clerk.PostAsJsonAsync("/api/members", new { nameEn = "Test", joinedOn = "2026-10-30", shares = 2, idempotencyKey = Json.Key() });
        Assert.Equal("SHARES_OUT_OF_RANGE", (await tooFew.BodyAsync()).GetProperty("code").GetString());
    }

    [Fact]
    public async Task Member_search_finds_by_name_and_account_number()
    {
        var clerk = await api.LoginAsync("clerk1");
        var byName = await (await clerk.GetAsync("/api/members?q=laks")).BodyAsync();
        Assert.Contains(byName.GetProperty("items").EnumerateArray(), m => m.GetProperty("nameEn").GetString() == "Lakshmi");
        var byAccount = await (await clerk.GetAsync("/api/members?q=SB-KLD-000001")).BodyAsync();
        Assert.Equal("Ravi", byAccount.GetProperty("items")[0].GetProperty("nameEn").GetString());
    }

    [Fact]
    public async Task Reversal_restores_the_balance_and_needs_a_manager()
    {
        var cashier = await api.LoginAsync("cashier1");
        var manager = await api.LoginAsync("manager1");
        var before = await BalanceAsync(cashier, "SB-KLD-000003");
        var deposit = await (await cashier.PostAsJsonAsync("/api/accounts/SB-KLD-000003/deposits", new { amount = "300.00", idempotencyKey = Json.Key() })).BodyAsync();
        var voucherId = deposit.GetProperty("voucherId").GetInt64();

        var byCashier = await cashier.PostAsJsonAsync($"/api/vouchers/{voucherId}/reverse", new { reason = "wrong account" });
        Assert.Equal(HttpStatusCode.Forbidden, byCashier.StatusCode);

        var reversed = await manager.PostAsJsonAsync($"/api/vouchers/{voucherId}/reverse", new { reason = "wrong account" });
        Assert.Equal(HttpStatusCode.OK, reversed.StatusCode);
        Assert.Equal(before, await BalanceAsync(cashier, "SB-KLD-000003"));

        var twice = await manager.PostAsJsonAsync($"/api/vouchers/{voucherId}/reverse", new { reason = "again" });
        Assert.Equal(HttpStatusCode.Conflict, twice.StatusCode);
    }

    [Fact]
    public async Task Statement_shows_a_running_balance()
    {
        var cashier = await api.LoginAsync("cashier1");
        var lines = (await (await cashier.GetAsync("/api/accounts/SB-KLD-000001/statement")).BodyAsync()).EnumerateArray().ToList();
        Assert.NotEmpty(lines);
        Assert.Equal(await BalanceAsync(cashier, "SB-KLD-000001"), lines[^1].Money("balance"));
    }

    [Fact]
    public async Task Consolidated_trial_balance_is_for_managers_only()
    {
        var cashier = await api.LoginAsync("cashier1");
        Assert.Equal(HttpStatusCode.Forbidden, (await cashier.GetAsync("/api/reports/trial-balance")).StatusCode);
        var manager = await api.LoginAsync("manager1");
        var tb = await (await manager.GetAsync("/api/reports/trial-balance?consolidated=true")).BodyAsync();
        Assert.Equal(tb.Money("totalDebit"), tb.Money("totalCredit"));
    }
}

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Sangha.Tests;

/// <summary>The receipt page behind the passbook's eye icon.</summary>
public sealed class ReceiptTests(ReceiptFixture api) : IClassFixture<ReceiptFixture>
{
    [Fact]
    public async Task Deposit_receipt_shows_the_member_the_account_and_the_balance_after()
    {
        var cashier = await api.LoginAsync("cashier1");
        var dep = await (await cashier.PostAsJsonAsync("/api/accounts/SB-KLD-000001/deposits", new { amount = "1100.00", narration = "Milk money", idempotencyKey = Json.Key() })).BodyAsync();
        var id = dep.GetProperty("voucherId").GetInt64();

        var r = await (await cashier.GetAsync($"/api/vouchers/{id}/receipt")).BodyAsync();
        Assert.Equal("CASH", r.GetProperty("mode").GetString());
        Assert.Equal("1100.00", r.GetProperty("total").GetString());
        Assert.Equal("M-KLD-000001", r.GetProperty("member").GetProperty("memberNo").GetString());
        var line = Assert.Single(r.GetProperty("lines").EnumerateArray());
        Assert.Equal("SB-KLD-000001", line.GetProperty("accountNo").GetString());
        Assert.Equal("CR", line.GetProperty("side").GetString());
        Assert.Equal(dep.GetProperty("newBalance").GetString(), line.GetProperty("balanceAfter").GetString());
        Assert.Equal("Milk money", r.GetProperty("narration").GetString());
        Assert.False(string.IsNullOrEmpty(r.GetProperty("sangha").GetProperty("nameEn").GetString()));
        Assert.Equal(0, r.GetProperty("printCount").GetInt32());
    }

    [Fact]
    public async Task Prints_are_counted_so_reprints_say_duplicate()
    {
        var cashier = await api.LoginAsync("cashier1");
        var id = (await (await cashier.PostAsJsonAsync("/api/accounts/SB-KLD-000001/deposits", new { amount = "50.00", idempotencyKey = Json.Key() })).BodyAsync())
            .GetProperty("voucherId").GetInt64();
        Assert.Equal(1, (await (await cashier.PostAsJsonAsync($"/api/vouchers/{id}/printed", new { copies = "SINGLE" })).BodyAsync()).GetProperty("printCount").GetInt32());
        Assert.Equal(2, (await (await cashier.PostAsJsonAsync($"/api/vouchers/{id}/printed", new { copies = "OFFICE_AND_MEMBER" })).BodyAsync()).GetProperty("printCount").GetInt32());
        Assert.Equal(2, (await (await cashier.GetAsync($"/api/vouchers/{id}/receipt")).BodyAsync()).GetProperty("printCount").GetInt32());
    }

    [Fact]
    public async Task Admission_receipt_lists_shares_fee_and_savings_and_totals_the_cash()
    {
        var clerk = await api.LoginAsync("clerk1");
        var m = await (await clerk.PostAsJsonAsync("/api/members", new
        {
            nameEn = "Kashibai Patil", fatherOrSpouse = "Siddappa", gender = "F", dateOfBirth = "1980-02-02",
            phone = "9" + Random.Shared.NextInt64(100_000_000, 999_999_999), joinedOn = "2026-10-30",
            currentAddress = new { line = "Ward 1", villageCity = "Kaladagi" }, permanentSameAsCurrent = true,
            shares = 10, savingsOpeningDeposit = "500.00", idempotencyKey = Json.Key(),
        })).BodyAsync();
        var pb = await (await clerk.GetAsync($"/api/members/{m.GetProperty("id").GetInt64()}/passbook")).BodyAsync();
        var id = pb.GetProperty("entries")[0].GetProperty("voucherId").GetInt64();

        var r = await (await clerk.GetAsync($"/api/vouchers/{id}/receipt")).BodyAsync();
        var lines = r.GetProperty("lines").EnumerateArray().ToList();
        Assert.Equal(3, lines.Count); // shares, admission fee, savings deposit
        var sum = lines.Sum(l => decimal.Parse(l.GetProperty("amount").GetString()!));
        Assert.Equal(sum.ToString("0.00"), r.GetProperty("total").GetString());
        Assert.Contains(lines, l => l.GetProperty("accountNo").ValueKind == JsonValueKind.Null); // the fee goes to income, not a member account
    }

    [Fact]
    public async Task Reversed_receipts_point_to_each_other()
    {
        var cashier = await api.LoginAsync("cashier1");
        var manager = await api.LoginAsync("manager1");
        var id = (await (await cashier.PostAsJsonAsync("/api/accounts/SB-KLD-000001/deposits", new { amount = "75.00", idempotencyKey = Json.Key() })).BodyAsync())
            .GetProperty("voucherId").GetInt64();
        var rev = await manager.PostAsJsonAsync($"/api/vouchers/{id}/reverse", new { reason = "Wrong account" });
        Assert.Equal(HttpStatusCode.OK, rev.StatusCode);

        var original = await (await cashier.GetAsync($"/api/vouchers/{id}/receipt")).BodyAsync();
        var reversalId = original.GetProperty("reversedByVoucherId").GetInt64();
        var reversal = await (await cashier.GetAsync($"/api/vouchers/{reversalId}/receipt")).BodyAsync();
        Assert.Equal(original.GetProperty("voucherNo").GetString(), reversal.GetProperty("reversesVoucherNo").GetString());
        Assert.Equal(HttpStatusCode.NotFound, (await cashier.GetAsync("/api/vouchers/99999999/receipt")).StatusCode);
    }
}

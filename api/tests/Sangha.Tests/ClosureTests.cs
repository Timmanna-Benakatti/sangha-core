using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Sangha.Tests;

/// <summary>Admission charges set by the sangha, and closing a membership on the signed closure form.</summary>
public sealed class ClosureTests(ClosureFixture api) : IClassFixture<ClosureFixture>
{
    private static string Phone() => "9" + Random.Shared.NextInt64(100_000_000, 999_999_999);

    private static object Member(string[]? charges = null, string savings = "500.00") => new
    {
        nameEn = "Hanamavva Madar", fatherOrSpouse = "Bheemappa", gender = "F", dateOfBirth = "1977-07-07", phone = Phone(),
        joinedOn = "2026-10-30", currentAddress = new { line = "Ward 4", villageCity = "Kaladagi" }, permanentSameAsCurrent = true,
        shares = 10, savingsOpeningDeposit = savings, idempotencyKey = Json.Key(), optionalCharges = charges,
    };

    private async Task<JsonElement> AdmitAsync(HttpClient clerk, string[]? charges = null)
    {
        var res = await clerk.PostAsJsonAsync("/api/members", Member(charges));
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        return await res.BodyAsync();
    }

    private static object CloseBody(bool form = true) => new { applicationDate = "2026-10-30", reason = "Moving to Bengaluru", formReceived = form, idempotencyKey = Json.Key() };

    [Fact]
    public async Task Optional_charges_are_collected_only_when_ticked_and_show_by_name_on_the_receipt()
    {
        var clerk = await api.LoginAsync("clerk1");
        var m = await AdmitAsync(clerk, ["KALYAN_FUND"]);
        var r = await (await clerk.GetAsync($"/api/vouchers/{m.GetProperty("admissionVoucherId").GetInt64()}/receipt")).BodyAsync();
        var names = r.GetProperty("lines").EnumerateArray().Select(l => l.GetProperty("nameEn").GetString()).ToList();
        Assert.Contains("Admission fee", names);
        Assert.Contains("Kalyan (member welfare) fund", names);
        Assert.DoesNotContain("Building fund", names);
        Assert.Equal("1650.00", r.GetProperty("total").GetString()); // shares 1000 + fee 100 + Kalyan 50 + savings 500

        var unknown = await clerk.PostAsJsonAsync("/api/members", Member(["GYM_FUND"]));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, unknown.StatusCode);
    }

    [Fact]
    public async Task Managers_set_charges_and_the_admission_fee_cannot_be_switched_off()
    {
        var clerk = await api.LoginAsync("clerk1");
        var manager = await api.LoginAsync("manager1");
        Assert.Equal(HttpStatusCode.Forbidden, (await clerk.PutAsJsonAsync("/api/settings/admission-charges/MISC", new { amount = "10.00", isActive = true, defaultOn = false })).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await manager.PutAsJsonAsync("/api/settings/admission-charges/MISC", new { amount = "0.00", isActive = true, defaultOn = false })).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await manager.PutAsJsonAsync("/api/settings/admission-charges/ADMISSION_FEE", new { amount = "100.00", isActive = false, defaultOn = true })).StatusCode);

        var ok = await (await manager.PutAsJsonAsync("/api/settings/admission-charges/MISC", new { amount = "20.00", isActive = true, defaultOn = true })).BodyAsync();
        Assert.Equal("20.00", ok.GetProperty("amount").GetString());
        var list = (await (await clerk.GetAsync("/api/settings/admission-charges")).BodyAsync()).EnumerateArray().ToList();
        Assert.True(list.Single(c => c.GetProperty("code").GetString() == "ADMISSION_FEE").GetProperty("mandatory").GetBoolean());
        await manager.PutAsJsonAsync("/api/settings/admission-charges/MISC", new { amount = "20.00", isActive = false, defaultOn = false });
    }

    [Fact]
    public async Task Closure_refunds_shares_and_savings_keeps_fees_and_closes_everything_after_approval()
    {
        var clerk = await api.LoginAsync("clerk1");
        var manager = await api.LoginAsync("manager1");
        var m = await AdmitAsync(clerk, ["BUILDING_FUND"]);
        var id = m.GetProperty("id").GetInt64();

        var preview = await (await clerk.GetAsync($"/api/members/{id}/closure")).BodyAsync();
        Assert.Equal("1500.00", preview.GetProperty("total").GetString());
        Assert.Equal(0, preview.GetProperty("blockers").GetArrayLength());
        var kept = preview.GetProperty("notRefunded").EnumerateArray().Select(k => k.GetProperty("nameEn").GetString()).ToList();
        Assert.Contains("Admission fee", kept);
        Assert.Contains("Building fund", kept);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await clerk.PostAsJsonAsync($"/api/members/{id}/closure", CloseBody(form: false))).StatusCode);
        var sent = await (await clerk.PostAsJsonAsync($"/api/members/{id}/closure", CloseBody())).BodyAsync();
        var requestId = sent.GetProperty("requestId").GetInt64();
        var again = await clerk.PostAsJsonAsync($"/api/members/{id}/closure", CloseBody());
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
        Assert.Equal("CLOSURE_PENDING", (await again.BodyAsync()).GetProperty("code").GetString());

        Assert.Equal(HttpStatusCode.Forbidden, (await clerk.PostAsync($"/api/approvals/{requestId}/approve", null)).StatusCode); // clerks cannot approve
        var approved = await manager.PostAsync($"/api/approvals/{requestId}/approve", null);
        Assert.Equal(HttpStatusCode.OK, approved.StatusCode);

        var after = await (await clerk.GetAsync($"/api/members/{id}")).BodyAsync();
        Assert.Equal("CLOSED", after.GetProperty("status").GetString());
        Assert.Equal("Moving to Bengaluru", after.GetProperty("closureReason").GetString());
        Assert.All(after.GetProperty("accounts").EnumerateArray(), a =>
        {
            Assert.Equal("CLOSED", a.GetProperty("status").GetString());
            Assert.Equal("0.00", a.GetProperty("balance").GetString());
        });

        var payout = (await (await clerk.GetAsync($"/api/members/{id}/closure")).BodyAsync()).GetProperty("payoutVoucherId").GetInt64();
        var receipt = await (await clerk.GetAsync($"/api/vouchers/{payout}/receipt")).BodyAsync();
        Assert.Equal("PAYMENT", receipt.GetProperty("voucherType").GetString());
        Assert.Equal("1500.00", receipt.GetProperty("total").GetString());

        var sb = after.GetProperty("accounts").EnumerateArray().First(a => a.GetProperty("productKind").GetString() == "SAVINGS").GetProperty("accountNo").GetString();
        var cashier = await api.LoginAsync("cashier1");
        Assert.NotEqual(HttpStatusCode.OK, (await cashier.PostAsJsonAsync($"/api/accounts/{sb}/deposits", new { amount = "10.00", idempotencyKey = Json.Key() })).StatusCode);
        var edit = await clerk.PutAsJsonAsync($"/api/members/{id}/references", new { version = after.GetProperty("version").GetInt32(), references = Array.Empty<object>() });
        Assert.Equal("MEMBER_CLOSED", (await edit.BodyAsync()).GetProperty("code").GetString());
    }

    [Fact]
    public async Task Approval_is_refused_if_money_moved_after_the_closure_was_sent()
    {
        var clerk = await api.LoginAsync("clerk1");
        var manager = await api.LoginAsync("manager1");
        var cashier = await api.LoginAsync("cashier1");
        var m = await AdmitAsync(clerk);
        var id = m.GetProperty("id").GetInt64();
        var requestId = (await (await clerk.PostAsJsonAsync($"/api/members/{id}/closure", CloseBody())).BodyAsync()).GetProperty("requestId").GetInt64();

        var sb = m.GetProperty("accounts").EnumerateArray().First(a => a.GetProperty("productKind").GetString() == "SAVINGS").GetProperty("accountNo").GetString();
        Assert.Equal(HttpStatusCode.OK, (await cashier.PostAsJsonAsync($"/api/accounts/{sb}/deposits", new { amount = "100.00", idempotencyKey = Json.Key() })).StatusCode);

        var res = await manager.PostAsync($"/api/approvals/{requestId}/approve", null);
        Assert.Equal(HttpStatusCode.Conflict, res.StatusCode);
        Assert.Equal("BALANCES_CHANGED", (await res.BodyAsync()).GetProperty("code").GetString());
        Assert.Equal("ACTIVE", (await (await clerk.GetAsync($"/api/members/{id}")).BodyAsync()).GetProperty("status").GetString());
    }
}

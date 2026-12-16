using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Sangha.Tests;

/// <summary>The activity log: who did what, to which member, from where; and that it cannot be quietly changed.</summary>
public sealed class AuditTests(AuditFixture api) : IClassFixture<AuditFixture>
{
    [Fact]
    public async Task Money_actions_show_the_member_the_voucher_and_the_amount()
    {
        var cashier = await api.LoginAsync("cashier1");
        var manager = await api.LoginAsync("manager1");
        var dep = await (await cashier.PostAsJsonAsync("/api/accounts/SB-KLD-000001/deposits", new { amount = "345.00", idempotencyKey = Json.Key() })).BodyAsync();

        var page = await (await manager.GetAsync("/api/audit?category=MONEY")).BodyAsync();
        var e = page.GetProperty("items").EnumerateArray().First(i => i.GetProperty("voucherNo").GetString() == dep.GetProperty("voucherNo").GetString());
        Assert.Equal("SB_DEPOSIT_CASH", e.GetProperty("action").GetString());
        Assert.Equal(1, e.GetProperty("memberId").GetInt64());
        Assert.Equal("345.00", e.GetProperty("amount").GetString());
        Assert.Equal("Cashier", e.GetProperty("userName").GetString());
        Assert.Equal("CASHIER", e.GetProperty("role").GetString());
        Assert.True(page.GetProperty("categoryCounts").GetProperty("MONEY").GetInt32() >= 1);

        var byMember = await (await manager.GetAsync("/api/audit?memberId=1")).BodyAsync();
        Assert.All(byMember.GetProperty("items").EnumerateArray(), i => Assert.Equal(1, i.GetProperty("memberId").GetInt64()));
    }

    [Fact]
    public async Task Only_managers_auditors_and_admins_see_the_log()
    {
        var clerk = await api.LoginAsync("clerk1");
        Assert.Equal(HttpStatusCode.Forbidden, (await clerk.GetAsync("/api/audit")).StatusCode);
        var manager = await api.LoginAsync("manager1");
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await manager.GetAsync("/api/audit?category=GOSSIP")).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await manager.GetAsync("/api/audit?from=2026-12-10&to=2026-12-01")).StatusCode);
    }

    [Fact]
    public async Task Failed_logins_are_logged_even_for_unknown_usernames()
    {
        using var anon = api.CreateClient();
        await anon.PostAsJsonAsync("/api/auth/login", new { sangha = "test-audit", username = "nobody", password = "x" });
        await anon.PostAsJsonAsync("/api/auth/login", new { sangha = "test-audit", username = "clerk1", password = "wrong" });
        var manager = await api.LoginAsync("manager1");
        var items = (await (await manager.GetAsync("/api/audit?log=ACCESS&category=FAILED")).BodyAsync()).GetProperty("items").EnumerateArray().ToList();
        Assert.Contains(items, i => i.GetProperty("action").GetString() == "LOGIN_FAILED" && (i.GetProperty("details").GetString() ?? "").Contains("nobody")
            && i.GetProperty("details").GetString()!.Contains("UNKNOWN_USER"));
        Assert.Contains(items, i => i.GetProperty("action").GetString() == "LOGIN_FAILED" && i.GetProperty("userName").GetString() == "Clerk"
            && i.GetProperty("details").GetString()!.Contains("WRONG_PASSWORD"));
    }

    [Fact]
    public async Task Sign_ins_passwords_and_lockouts_have_their_own_log()
    {
        var admin = await api.LoginAsync("admin");
        var name = "lock" + Guid.NewGuid().ToString("N")[..6];
        var created = await (await admin.PostAsJsonAsync("/api/users", new { username = name, fullName = "Lock Test", preferredLang = "kn", roles = new[] { new { branchId = 1, role = "CLERK" } } })).BodyAsync();
        var id = created.GetProperty("user").GetProperty("id").GetInt64();

        // Five wrong passwords lock the account; trying again while locked is recorded too
        using var anon = api.CreateClient();
        for (var i = 0; i < 5; i++)
            await anon.PostAsJsonAsync("/api/auth/login", new { sangha = "test-audit", username = name, password = "wrong-" + i });
        var blocked = await anon.PostAsJsonAsync("/api/auth/login", new { sangha = "test-audit", username = name, password = "wrong" });
        Assert.Equal((HttpStatusCode)423, blocked.StatusCode);

        var mine = (await (await admin.GetAsync($"/api/audit?log=ACCESS&userId={id}")).BodyAsync()).GetProperty("items").EnumerateArray().ToList();
        Assert.Single(mine, i => i.GetProperty("action").GetString() == "ACCOUNT_LOCKED");
        Assert.Equal(5, mine.Count(i => i.GetProperty("details").GetString()?.Contains("WRONG_PASSWORD") == true));
        Assert.Single(mine, i => i.GetProperty("details").GetString()?.Contains("\"LOCKED\"") == true);

        // Signing out is recorded, with whether the person or the idle timer did it
        var clerk = await api.LoginAsync("clerk1");
        Assert.Equal(HttpStatusCode.NoContent, (await clerk.PostAsJsonAsync("/api/auth/logout", new { reason = "IDLE" })).StatusCode);
        var signins = await (await admin.GetAsync("/api/audit?log=ACCESS&category=SIGNIN")).BodyAsync();
        Assert.Contains(signins.GetProperty("items").EnumerateArray(), i => i.GetProperty("action").GetString() == "LOGOUT" && i.GetProperty("details").GetString()!.Contains("IDLE"));
        Assert.Equal(["FAILED", "PASSWORD", "SIGNIN", "USERS"], signins.GetProperty("categoryCounts").EnumerateObject().Select(c => c.Name).Order().ToArray());

        // The transactions log no longer carries sign-ins, and each log only takes its own categories
        var activity = await (await admin.GetAsync("/api/audit")).BodyAsync();
        Assert.DoesNotContain(activity.GetProperty("items").EnumerateArray(), i => i.GetProperty("action").GetString() is "LOGIN" or "LOGIN_FAILED" or "LOGOUT");
        Assert.False(activity.GetProperty("categoryCounts").TryGetProperty("SIGNIN", out _));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await admin.GetAsync("/api/audit?category=SIGNIN")).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await admin.GetAsync("/api/audit?log=ACCESS&category=MONEY")).StatusCode);

        // Staff accounts: the locked one comes first
        var accounts = (await (await admin.GetAsync("/api/audit/accounts")).BodyAsync()).EnumerateArray().ToList();
        Assert.Equal(name, accounts[0].GetProperty("username").GetString());
        Assert.Equal("LOCKED", accounts[0].GetProperty("status").GetString());
        var clerkOnly = await api.LoginAsync("clerk1");
        Assert.Equal(HttpStatusCode.Forbidden, (await clerkOnly.GetAsync("/api/audit/accounts")).StatusCode);
    }

    [Fact]
    public async Task The_chain_checks_out_and_exports_are_logged()
    {
        var manager = await api.LoginAsync("manager1");
        var check = await (await manager.GetAsync("/api/audit/verify")).BodyAsync();
        Assert.True(check.GetProperty("checked").GetInt64() > 0);
        Assert.Equal(JsonValueKind.Null, check.GetProperty("firstBrokenId").ValueKind);

        var csv = await manager.GetAsync("/api/audit/export");
        Assert.Equal(HttpStatusCode.OK, csv.StatusCode);
        var items = (await (await manager.GetAsync("/api/audit?category=SETTINGS")).BodyAsync()).GetProperty("items").EnumerateArray();
        Assert.Contains(items, i => i.GetProperty("action").GetString() == "AUDIT_EXPORTED");
    }
}

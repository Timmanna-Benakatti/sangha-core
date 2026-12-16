using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace Sangha.Tests;

/// <summary>Managing staff from the screen, and the rules that keep it safe.</summary>
public sealed class UserAdminTests(UsersFixture api) : IClassFixture<UsersFixture>
{
    private static string Name() => "u" + Random.Shared.Next(100000, 999999);

    private async Task<(JsonElement User, string Temp)> CreateAsync(HttpClient by, string role = "CLERK", short branch = 1, string? username = null)
    {
        var res = await by.PostAsJsonAsync("/api/users", new { username = username ?? Name(), fullName = "Basavaraj Hiremath", preferredLang = "kn", roles = new[] { new { branchId = branch, role } } });
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var body = await res.BodyAsync();
        return (body.GetProperty("user"), body.GetProperty("temporaryPassword").GetString()!);
    }

    private async Task<(HttpResponseMessage Res, HttpClient Client, JsonElement Body)> SignInAsync(string username, string password)
    {
        var client = api.CreateClient();
        var res = await client.PostAsJsonAsync("/api/auth/login", new { sangha = api.SanghaCode, username, password });
        var body = await res.BodyAsync();
        if (res.IsSuccessStatusCode)
        {
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", body.GetProperty("token").GetString());
            client.DefaultRequestHeaders.Add("X-Branch-Id", "1");
        }
        return (res, client, body);
    }

    [Fact]
    public async Task A_new_user_must_choose_a_password_before_doing_anything()
    {
        var admin = await api.LoginAsync("admin");
        var (user, temp) = await CreateAsync(admin);
        Assert.True(user.GetProperty("mustChangePassword").GetBoolean());
        Assert.Equal(10, temp.Length);

        var (_, client, login) = await SignInAsync(user.GetProperty("username").GetString()!, temp);
        Assert.True(login.GetProperty("user").GetProperty("mustChangePassword").GetBoolean());
        var blocked = await client.GetAsync("/api/session");
        Assert.Equal(HttpStatusCode.Forbidden, blocked.StatusCode);
        Assert.Equal("PASSWORD_CHANGE_REQUIRED", (await blocked.BodyAsync()).GetProperty("code").GetString());

        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await client.PostAsJsonAsync("/api/auth/change-password", new { currentPassword = temp, newPassword = temp })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsJsonAsync("/api/auth/change-password", new { currentPassword = temp, newPassword = "Kaladagi2026" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/session")).StatusCode);
    }

    [Fact]
    public async Task Managers_look_after_their_branch_staff_but_not_administrators()
    {
        var manager = await api.LoginAsync("manager1");
        await CreateAsync(manager, "CASHIER", 1);
        Assert.Equal(HttpStatusCode.Forbidden, (await manager.PostAsJsonAsync("/api/users", new { username = Name(), fullName = "Xyz Abc", roles = new[] { new { branchId = 1, role = "ADMIN" } } })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await manager.PostAsJsonAsync("/api/users", new { username = Name(), fullName = "Xyz Abc", roles = new[] { new { branchId = 2, role = "CLERK" } } })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await manager.PostAsync("/api/users/1/reset-password", null)).StatusCode); // the administrator
        var options = await (await manager.GetAsync("/api/users/options")).BodyAsync();
        Assert.DoesNotContain(options.GetProperty("roles").EnumerateArray(), r => r.GetProperty("code").GetString() == "ADMIN");

        var clerk = await api.LoginAsync("clerk1");
        Assert.Equal(HttpStatusCode.Forbidden, (await clerk.GetAsync("/api/users")).StatusCode);
    }

    [Fact]
    public async Task Lock_unlock_disable_enable_and_reset_take_effect_at_once()
    {
        var admin = await api.LoginAsync("admin");
        var (user, temp) = await CreateAsync(admin);
        var id = user.GetProperty("id").GetInt64();
        var username = user.GetProperty("username").GetString()!;
        var (_, client, _) = await SignInAsync(username, temp);
        await client.PostAsJsonAsync("/api/auth/change-password", new { currentPassword = temp, newPassword = "Arakeri2026x" });

        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsync($"/api/users/{id}/lock", null)).StatusCode);
        Assert.Equal((HttpStatusCode)423, (await SignInAsync(username, "Arakeri2026x")).Res.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/session")).StatusCode); // the open session stops too
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsync($"/api/users/{id}/unlock", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await SignInAsync(username, "Arakeri2026x")).Res.StatusCode);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await admin.PostAsJsonAsync($"/api/users/{id}/disable", new { reason = "" })).StatusCode);
        var disabled = await (await admin.PostAsJsonAsync($"/api/users/{id}/disable", new { reason = "Left the sangha" })).BodyAsync();
        Assert.Equal("DISABLED", disabled.GetProperty("status").GetString());
        Assert.Equal(HttpStatusCode.Unauthorized, (await SignInAsync(username, "Arakeri2026x")).Res.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsync($"/api/users/{id}/enable", null)).StatusCode);

        var reset = await (await admin.PostAsync($"/api/users/{id}/reset-password", null)).BodyAsync();
        Assert.Equal(HttpStatusCode.Unauthorized, (await SignInAsync(username, "Arakeri2026x")).Res.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await SignInAsync(username, reset.GetProperty("temporaryPassword").GetString()!)).Res.StatusCode);
    }

    [Fact]
    public async Task Nobody_locks_themselves_out_and_a_cashier_with_cash_stays_until_handover()
    {
        var admin = await api.LoginAsync("admin");
        Assert.Equal("OWN_ACCOUNT", (await (await admin.PostAsync("/api/users/1/lock", null)).BodyAsync()).GetProperty("code").GetString());
        Assert.Equal("OWN_ROLES", (await (await admin.PutAsJsonAsync("/api/users/1", new { fullName = "Administrator", roles = new[] { new { branchId = 1, role = "CLERK" } } })).BodyAsync()).GetProperty("code").GetString());

        var cashier = await api.LoginAsync("cashier1");
        await cashier.PostAsJsonAsync("/api/accounts/SB-KLD-000001/deposits", new { amount = "10.00", idempotencyKey = Json.Key() });
        var res = await admin.PostAsJsonAsync("/api/users/4/disable", new { reason = "Transferred" });
        Assert.Equal("DRAWER_NOT_EMPTY", (await res.BodyAsync()).GetProperty("code").GetString());
    }

    [Fact]
    public async Task Cash_drawers_go_only_to_roles_that_handle_cash_one_per_branch()
    {
        var admin = await api.LoginAsync("admin");
        var (cashier, _) = await CreateAsync(admin, "CASHIER");
        var id = cashier.GetProperty("id").GetInt64();
        var withDrawer = await (await admin.PostAsJsonAsync($"/api/users/{id}/drawers", new { branchId = 1 })).BodyAsync();
        var drawer = withDrawer.GetProperty("drawers").EnumerateArray().Single();
        Assert.StartsWith("TL-KLD-", drawer.GetProperty("accountNo").GetString());
        Assert.Equal("DRAWER_EXISTS", (await (await admin.PostAsJsonAsync($"/api/users/{id}/drawers", new { branchId = 1 })).BodyAsync()).GetProperty("code").GetString());

        var (auditor, _) = await CreateAsync(admin, "AUDITOR");
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await admin.PostAsJsonAsync($"/api/users/{auditor.GetProperty("id").GetInt64()}/drawers", new { branchId = 1 })).StatusCode);

        var log = await (await admin.GetAsync("/api/audit?log=ACCESS&category=USERS")).BodyAsync();
        Assert.Contains(log.GetProperty("items").EnumerateArray(), i => i.GetProperty("action").GetString() == "DRAWER_OPENED");
    }
}

using System.Net;
using System.Net.Http.Json;

namespace Sangha.Tests;

public sealed class DashboardTests(DashboardFixture api) : IClassFixture<DashboardFixture>
{
    private static decimal D(System.Text.Json.JsonElement e) => decimal.Parse(e.GetString()!);

    [Fact]
    public async Task Dashboard_totals_agree_with_the_cash_posted_today()
    {
        var cashier = await api.LoginAsync("cashier1");
        var before = await (await cashier.GetAsync("/api/dashboard")).BodyAsync();
        await cashier.PostAsJsonAsync("/api/accounts/SB-KLD-000001/deposits", new { amount = "1000.00", idempotencyKey = Json.Key() });
        await cashier.PostAsJsonAsync("/api/accounts/SB-KLD-000001/withdrawals", new { amount = "200.00", idempotencyKey = Json.Key() });
        var after = await (await cashier.GetAsync("/api/dashboard")).BodyAsync();

        var t0 = before.GetProperty("today"); var t1 = after.GetProperty("today");
        Assert.Equal(D(t0.GetProperty("in")) + 1000m, D(t1.GetProperty("in")));
        Assert.Equal(D(t0.GetProperty("out")) + 200m, D(t1.GetProperty("out")));
        Assert.Equal(D(t1.GetProperty("in")) - D(t1.GetProperty("out")), D(t1.GetProperty("net")));

        var last = after.GetProperty("trend").EnumerateArray().Last();
        Assert.Equal(after.GetProperty("day").GetProperty("date").GetString(), last.GetProperty("date").GetString());
        Assert.Equal(D(t1.GetProperty("in")), D(last.GetProperty("in")));
        Assert.Equal(30, after.GetProperty("trend").GetArrayLength());

        var recent = after.GetProperty("recent").EnumerateArray().First();
        Assert.Equal("OUT", recent.GetProperty("direction").GetString());
        Assert.Equal("200.00", recent.GetProperty("amount").GetString());
        Assert.Contains(after.GetProperty("staff").EnumerateArray(), s => s.GetProperty("name").GetString() == "Cashier");
    }

    [Fact]
    public async Task All_branches_view_is_for_managers()
    {
        var clerk = await api.LoginAsync("clerk1");
        Assert.Equal(HttpStatusCode.Forbidden, (await clerk.GetAsync("/api/dashboard?allBranches=true")).StatusCode);
        var manager = await api.LoginAsync("manager1");
        var all = await (await manager.GetAsync("/api/dashboard?allBranches=true")).BodyAsync();
        Assert.True(all.GetProperty("allBranches").GetBoolean());
        Assert.True(all.GetProperty("branches").GetArrayLength() >= 2);
        Assert.True(all.GetProperty("position").GetProperty("activeMembers").GetInt32() >= 3);
    }
}

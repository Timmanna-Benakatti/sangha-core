using System.Net;
using System.Net.Http.Json;
using System.Text;

namespace Sangha.Tests;

public sealed class MemberListTests(MemberListFixture api) : IClassFixture<MemberListFixture>
{
    private static string Phone() => "9" + Random.Shared.NextInt64(100_000_000, 999_999_999);

    private async Task<long> AdmitAsync(HttpClient clerk, string name, string father)
    {
        var res = await clerk.PostAsJsonAsync("/api/members", new
        {
            nameEn = name, fatherOrSpouse = father, gender = "M", dateOfBirth = "1979-04-04", phone = Phone(), joinedOn = "2026-10-30",
            currentAddress = new { line = "Ward 2", villageCity = "Arakeri" }, permanentSameAsCurrent = true, shares = 10, idempotencyKey = Json.Key(),
        });
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        return (await res.BodyAsync()).GetProperty("id").GetInt64();
    }

    [Fact]
    public async Task List_searches_father_name_and_counts_each_status()
    {
        var clerk = await api.LoginAsync("clerk1");
        var father = "Fatherof" + Random.Shared.Next(100000, 999999);
        await AdmitAsync(clerk, "Basappa Talawar", father);

        var res = await (await clerk.GetAsync($"/api/members/list?q={father}&status=ACTIVE")).BodyAsync();
        Assert.Equal(1, res.GetProperty("total").GetInt32());
        var item = res.GetProperty("items")[0];
        Assert.Equal("Arakeri", item.GetProperty("village").GetString());
        Assert.Equal("Clerk", item.GetProperty("addedBy").GetString());
        Assert.Equal(1, res.GetProperty("statusCounts").GetProperty("ACTIVE").GetInt32());
        Assert.Equal(0, res.GetProperty("statusCounts").GetProperty("CLOSED").GetInt32());

        var closed = await (await clerk.GetAsync($"/api/members/list?q={father}&status=CLOSED")).BodyAsync();
        Assert.Equal(0, closed.GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task Filter_options_list_branches_and_staff()
    {
        var clerk = await api.LoginAsync("clerk1");
        await AdmitAsync(clerk, "Option Test", "Someone");
        var res = await clerk.GetAsync("/api/members/filters");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var body = await res.BodyAsync();
        Assert.True(body.GetProperty("branches").GetArrayLength() >= 1);
        Assert.Contains(body.GetProperty("staff").EnumerateArray(), s => s.GetProperty("nameEn").GetString() == "Clerk");
    }

    [Fact]
    public async Task List_checks_its_filters()
    {
        var clerk = await api.LoginAsync("clerk1");
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await clerk.GetAsync("/api/members/list?status=SLEEPING")).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await clerk.GetAsync("/api/members/list?joinedFrom=2026-12-01&joinedTo=2026-01-01")).StatusCode);
        var future = await (await clerk.GetAsync("/api/members/list?joinedFrom=2099-01-01")).BodyAsync();
        Assert.Equal(0, future.GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task Export_is_for_managers_and_is_excel_safe()
    {
        var clerk = await api.LoginAsync("clerk1");
        await AdmitAsync(clerk, "=HYPERLINK(\"x\")", "Safe test");
        Assert.Equal(HttpStatusCode.Forbidden, (await clerk.GetAsync("/api/members/export")).StatusCode);

        var manager = await api.LoginAsync("manager1");
        var res = await manager.GetAsync("/api/members/export?q=Safe%20test");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var bytes = await res.Content.ReadAsByteArrayAsync();
        Assert.Equal(Encoding.UTF8.GetPreamble(), bytes[..3]);
        var text = Encoding.UTF8.GetString(bytes[3..]);
        Assert.StartsWith("Member no,", text);
        Assert.Contains("\"'=HYPERLINK(\"\"x\"\")\"", text); // a formula is stored as text, not run
    }
}

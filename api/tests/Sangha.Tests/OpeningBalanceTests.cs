using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Sangha.Tests;

/// <summary>Bringing a branch's old books in: members from the register, heads from the trial balance, posted once.</summary>
public sealed class OpeningBalanceTests(OpeningFixture api) : IClassFixture<OpeningFixture>
{
    private static decimal Dec(JsonElement e) => decimal.Parse(e.ValueKind == JsonValueKind.String ? e.GetString()! : e.GetRawText(), System.Globalization.CultureInfo.InvariantCulture);

    private static object Row(string oldNo, string name, string joined, string? shares, string? savings, string? phone = null) => new
    {
        oldMemberNo = oldNo, nameEn = name, nameKn = (string?)null, fatherOrSpouse = "Basappa", gender = "M", dateOfBirth = "12-06-1980",
        phone, addressKn = "ಕಲಾದಗಿ", addressEn = "Kaladagi", joinedOn = joined, shares, shareAmount = (string?)null, savingsBalance = savings,
    };

    private static object Heads(params (string Gl, string? Dr, string? Cr)[] h) =>
        new { asOf = "2026-11-30", heads = h.Select(x => new { glCode = x.Gl, debit = x.Dr, credit = x.Cr }) };

    [Fact]
    public async Task A_new_branch_brings_in_members_and_heads_and_posts_once()
    {
        var admin = await api.LoginAsync("admin", 2);
        Assert.Equal("AS_OF_REQUIRED", (await (await admin.PostAsJsonAsync("/api/opening/members", new { rows = new[] { Row("101", "Ravi", "01-04-2020", "20", "5000") }, dryRun = true })).BodyAsync()).GetProperty("code").GetString());
        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsJsonAsync("/api/opening", Heads())).StatusCode);

        // Every row is checked, and nothing goes in while any row is wrong
        var bad = await (await admin.PostAsJsonAsync("/api/opening/members", new
        {
            rows = new[]
            {
                Row("101", "Ravi Kumbar", "01-04-2020", "20", "5000"), Row("101", "Duplicate", "01-04-2020", "10", null),
                Row("103", "Late joiner", "01-01-2027", "10", null), Row("104", "Bad phone", "2021-05-10", "10", null, "12345"),
                Row("105", "Nothing held", "01-04-2020", null, null),
            },
            dryRun = false,
        })).BodyAsync();
        Assert.False(bad.GetProperty("imported").GetBoolean());
        var problems = bad.GetProperty("problems").EnumerateArray().Select(p => (p.GetProperty("row").GetInt32(), p.GetProperty("field").GetString())).ToList();
        Assert.Contains((3, "old_member_no"), problems);
        Assert.Contains((4, "joined_on"), problems);
        Assert.Contains((5, "phone"), problems);
        Assert.Contains((6, "shares"), problems);
        Assert.Equal(0, (await (await admin.GetAsync("/api/opening")).BodyAsync()).GetProperty("members").GetProperty("members").GetInt32());

        var ok = await (await admin.PostAsJsonAsync("/api/opening/members", new
        {
            rows = new[] { Row("101", "Ravi Kumbar", "01-04-2020", "20", "5000", "9448012345"), Row("102", "Lakshmi Hiremath", "15-06-2021", "10", "2500"), Row("103", "Shankar Patil", "2022-01-03", "5", null) },
            dryRun = false,
        })).BodyAsync();
        Assert.True(ok.GetProperty("imported").GetBoolean());
        Assert.Equal(3500m, Dec(ok.GetProperty("shares")));
        Assert.Equal(7500m, Dec(ok.GetProperty("savings")));

        // Member deposits come from the members, never typed
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await admin.PutAsJsonAsync("/api/opening", Heads(("2101", null, "100.00")))).StatusCode);

        // Out of balance: saved, but cannot be posted
        await admin.PutAsJsonAsync("/api/opening", Heads(("3101", "6000.00", null), ("3201", "15000.00", null)));
        var state = await (await admin.GetAsync("/api/opening")).BodyAsync();
        Assert.False(state.GetProperty("canPost").GetBoolean());
        Assert.Equal("OPENING_NOT_READY", (await (await admin.PostAsJsonAsync("/api/opening/post", new { confirm = "POST" })).BodyAsync()).GetProperty("code").GetString());

        await admin.PutAsJsonAsync("/api/opening", Heads(("3101", "6000.00", null), ("3201", "15000.00", null), ("3602", "4000.00", null),
            ("1202", null, "9000.00"), ("2201", null, "5000.00")));
        state = await (await admin.GetAsync("/api/opening")).BodyAsync();
        Assert.Equal(25000m, Dec(state.GetProperty("totalDebit")));
        Assert.Equal(25000m, Dec(state.GetProperty("totalCredit")));
        Assert.True(state.GetProperty("canPost").GetBoolean());

        var manager = await api.LoginAsync("manager1", 1);
        Assert.Equal(HttpStatusCode.Forbidden, (await manager.PostAsJsonAsync("/api/opening/post", new { confirm = "POST" })).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await admin.PostAsJsonAsync("/api/opening/post", new { confirm = "yes" })).StatusCode);

        var posted = await admin.PostAsJsonAsync("/api/opening/post", new { confirm = "POST" });
        var body = await posted.BodyAsync();
        Assert.True(posted.IsSuccessStatusCode, body.ToString());
        Assert.Equal("POSTED", body.GetProperty("status").GetString());
        var voucherId = body.GetProperty("voucherId").GetInt64();

        // The books now start from these figures
        var tb = await (await admin.GetAsync("/api/reports/trial-balance")).BodyAsync();
        Assert.Equal(25000m, Dec(tb.GetProperty("totalDebit")));
        Assert.Equal(7500m, Dec(tb.GetProperty("rows").EnumerateArray().Single(r => r.GetProperty("glCode").GetString() == "2101").GetProperty("credit")));
        var voucher = await (await admin.GetAsync($"/api/vouchers/{voucherId}")).BodyAsync();
        Assert.Equal("OPENING", voucher.GetProperty("eventCode").GetString());
        var members = await (await admin.GetAsync("/api/members/list?q=102")).BodyAsync();
        Assert.Contains("Lakshmi", members.GetRawText());

        // And it is final
        Assert.Equal("OPENING_POSTED", (await (await admin.PutAsJsonAsync("/api/opening", Heads())).BodyAsync()).GetProperty("code").GetString());
        Assert.Equal("OPENING_POSTED", (await (await admin.DeleteAsync("/api/opening/members")).BodyAsync()).GetProperty("code").GetString());
    }

    [Fact]
    public async Task A_branch_that_has_started_work_takes_no_opening_balances()
    {
        var admin = await api.LoginAsync("admin", 1);
        Assert.Equal("BRANCH_STARTED", (await (await admin.PutAsJsonAsync("/api/opening", Heads(("3101", "100.00", null)))).BodyAsync()).GetProperty("code").GetString());
    }

    [Fact]
    public async Task An_import_can_be_taken_back_before_posting()
    {
        var admin = await api.LoginAsync("admin", 1);
        var res = await admin.PostAsJsonAsync("/api/settings/branches", new { code = "BGK", nameEn = "Bagalkot branch", nameKn = "ಬಾಗಲಕೋಟೆ ಶಾಖೆ" });
        var profile = await res.BodyAsync();
        Assert.True(res.IsSuccessStatusCode, profile.ToString());
        var branchId = (short)profile.GetProperty("branches").EnumerateArray().Single(b => b.GetProperty("code").GetString() == "BGK").GetProperty("id").GetInt64();
        Assert.Equal("BRANCH_EXISTS", (await (await admin.PostAsJsonAsync("/api/settings/branches", new { code = "bgk", nameEn = "Again", nameKn = "ಮತ್ತೆ" })).BodyAsync()).GetProperty("code").GetString());

        var there = await api.LoginAsync("admin", branchId);
        await there.PutAsJsonAsync("/api/opening", Heads());
        var import = await (await there.PostAsJsonAsync("/api/opening/members", new { rows = new[] { Row("B1", "Mallappa", "01-04-2020", "10", "100") }, dryRun = false })).BodyAsync();
        Assert.True(import.GetProperty("imported").GetBoolean());
        var cleared = await (await there.DeleteAsync("/api/opening/members")).BodyAsync();
        Assert.Equal(0, cleared.GetProperty("members").GetProperty("members").GetInt32());
        // The same numbers can be imported again
        Assert.True((await (await there.PostAsJsonAsync("/api/opening/members", new { rows = new[] { Row("B1", "Mallappa", "01-04-2020", "10", "100") }, dryRun = false })).BodyAsync()).GetProperty("imported").GetBoolean());
    }
}

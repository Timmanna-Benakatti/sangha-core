using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Sangha.Tests;

/// <summary>The member page: passbook, activity log, notes, same-mobile list, documents.</summary>
public sealed class MemberRecordTests(MemberRecordFixture api) : IClassFixture<MemberRecordFixture>
{
    private const string TinyPng = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg==";
    private const long Ravi = 1; // demo member who owns SB-KLD-000001

    private static JsonElement LastEntry(JsonElement passbook) => passbook.GetProperty("entries").EnumerateArray().Last();

    [Fact]
    public async Task Passbook_groups_lines_by_voucher_and_carries_running_balances()
    {
        var cashier = await api.LoginAsync("cashier1");
        var clerk = await api.LoginAsync("clerk1");
        var before = await (await clerk.GetAsync($"/api/members/{Ravi}/passbook")).BodyAsync();
        var sbBefore = before.GetProperty("accounts").EnumerateArray().First(a => a.GetProperty("accountNo").GetString() == "SB-KLD-000001");

        var dep = await cashier.PostAsJsonAsync("/api/accounts/SB-KLD-000001/deposits", new { amount = "250.00", idempotencyKey = Json.Key() });
        Assert.Equal(HttpStatusCode.OK, dep.StatusCode);

        var after = await (await clerk.GetAsync($"/api/members/{Ravi}/passbook")).BodyAsync();
        var entry = LastEntry(after);
        var line = Assert.Single(entry.GetProperty("lines").EnumerateArray()); // the cash side is not the member's line
        Assert.Equal("SB-KLD-000001", line.GetProperty("accountNo").GetString());
        Assert.Equal("250.00", line.GetProperty("credit").GetString());
        var expected = decimal.Parse(sbBefore.GetProperty("closingBalance").GetString()!) + 250m;
        Assert.Equal(expected.ToString("0.00"), line.GetProperty("balance").GetString());

        var sbAfter = after.GetProperty("accounts").EnumerateArray().First(a => a.GetProperty("accountNo").GetString() == "SB-KLD-000001");
        var account = await (await clerk.GetAsync("/api/accounts/SB-KLD-000001")).BodyAsync();
        Assert.Equal(account.GetProperty("balance").GetString(), sbAfter.GetProperty("closingBalance").GetString());
    }

    [Fact]
    public async Task Passbook_date_range_is_checked_and_gives_opening_balances()
    {
        var clerk = await api.LoginAsync("clerk1");
        var bad = await clerk.GetAsync($"/api/members/{Ravi}/passbook?from=2026-12-01&to=2026-11-01");
        Assert.Equal(HttpStatusCode.UnprocessableEntity, bad.StatusCode);

        var future = await (await clerk.GetAsync($"/api/members/{Ravi}/passbook?from=2099-01-01")).BodyAsync();
        Assert.Equal(0, future.GetProperty("entries").GetArrayLength());
        foreach (var a in future.GetProperty("accounts").EnumerateArray())
            Assert.Equal(a.GetProperty("openingBalance").GetString(), a.GetProperty("closingBalance").GetString());

        Assert.Equal(HttpStatusCode.NotFound, (await clerk.GetAsync("/api/members/999999/passbook")).StatusCode);
    }

    [Fact]
    public async Task Activity_shows_money_and_notes_newest_first()
    {
        var cashier = await api.LoginAsync("cashier1");
        await cashier.PostAsJsonAsync("/api/accounts/SB-KLD-000001/deposits", new { amount = "10.00", idempotencyKey = Json.Key() });

        var note = await cashier.PostAsJsonAsync($"/api/members/{Ravi}/notes", new { text = "Member asked about gold loan rates" });
        Assert.Equal(HttpStatusCode.OK, note.StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await cashier.PostAsJsonAsync($"/api/members/{Ravi}/notes", new { text = "  " })).StatusCode);

        var items = (await (await cashier.GetAsync($"/api/members/{Ravi}/activity")).BodyAsync()).EnumerateArray().ToList();
        Assert.Equal("MEMBER_NOTE", items[0].GetProperty("action").GetString());
        Assert.Equal("Member asked about gold loan rates", items[0].GetProperty("note").GetString());
        Assert.Contains(items, i => i.GetProperty("action").GetString() == "SB_DEPOSIT_CASH");
    }

    [Fact]
    public async Task A_retried_deposit_is_logged_once()
    {
        var cashier = await api.LoginAsync("cashier1");
        var key = Json.Key();
        for (var i = 0; i < 3; i++)
            await cashier.PostAsJsonAsync("/api/accounts/SB-KLD-000001/deposits", new { amount = "77.00", idempotencyKey = key });
        var items = (await (await cashier.GetAsync($"/api/members/{Ravi}/activity")).BodyAsync()).EnumerateArray()
            .Where(i => i.GetProperty("action").GetString() == "SB_DEPOSIT_CASH" && i.GetProperty("amount").GetString() == "77.00");
        Assert.Single(items);
    }

    [Fact]
    public async Task Members_sharing_a_mobile_are_listed()
    {
        var clerk = await api.LoginAsync("clerk1");
        var phone = "9" + Random.Shared.NextInt64(100_000_000, 999_999_999);
        long Admit(JsonElement m) => m.GetProperty("id").GetInt64();
        var a = Admit(await (await clerk.PostAsJsonAsync("/api/members", Member("Lakshmi Kori", phone))).BodyAsync());
        var b = Admit(await (await clerk.PostAsJsonAsync("/api/members", Member("Hanamant Kori", phone))).BodyAsync());

        var same = (await (await clerk.GetAsync($"/api/members/{a}/same-mobile")).BodyAsync()).EnumerateArray().ToList();
        Assert.Equal(b, Assert.Single(same).GetProperty("id").GetInt64());
    }

    [Fact]
    public async Task Documents_can_be_added_and_replaced_by_staff_who_may_edit()
    {
        var clerk = await api.LoginAsync("clerk1");
        var cashier = await api.LoginAsync("cashier1");
        var photo = new { kind = "PHOTO", contentType = "image/png", base64 = TinyPng };

        Assert.Equal(HttpStatusCode.Forbidden, (await cashier.PutAsJsonAsync($"/api/members/{Ravi}/documents", photo)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await clerk.PutAsJsonAsync($"/api/members/{Ravi}/documents", photo)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await clerk.PutAsJsonAsync($"/api/members/{Ravi}/documents", photo)).StatusCode);

        var unmasked = await clerk.PutAsJsonAsync($"/api/members/{Ravi}/documents", new { kind = "AADHAAR", contentType = "image/png", base64 = TinyPng });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, unmasked.StatusCode);

        var member = await (await clerk.GetAsync($"/api/members/{Ravi}")).BodyAsync();
        Assert.Contains("PHOTO", member.GetProperty("documents").EnumerateArray().Select(d => d.GetString()));
        var actions = (await (await clerk.GetAsync($"/api/members/{Ravi}/activity")).BodyAsync()).EnumerateArray()
            .Select(i => i.GetProperty("action").GetString()).ToList();
        Assert.Contains("DOCUMENT_ADDED", actions);
        Assert.Contains("DOCUMENT_REPLACED", actions);
    }

    private static object Member(string name, string phone) => new
    {
        nameEn = name, fatherOrSpouse = "Yallappa", gender = "F", dateOfBirth = "1985-01-20", phone, joinedOn = "2026-10-30",
        currentAddress = new { line = "Ward 3", villageCity = "Kaladagi" }, permanentSameAsCurrent = true,
        shares = 10, idempotencyKey = Json.Key(),
    };
}

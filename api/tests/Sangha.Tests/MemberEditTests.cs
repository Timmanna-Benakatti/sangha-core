using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Sangha.Tests;

/// <summary>Editing a member after admission: one section at a time, checked, versioned and logged.</summary>
public sealed class MemberEditTests(MemberEditFixture api) : IClassFixture<MemberEditFixture>
{
    private static string Phone() => "9" + Random.Shared.NextInt64(100_000_000, 999_999_999);

    private async Task<(HttpClient Clerk, JsonElement Member)> NewMemberAsync()
    {
        var clerk = await api.LoginAsync("clerk1");
        var res = await clerk.PostAsJsonAsync("/api/members", new
        {
            nameEn = "Gangavva Hadimani", fatherOrSpouse = "Yamanappa", gender = "F", dateOfBirth = "1975-08-10", phone = Phone(),
            joinedOn = "2026-10-30", currentAddress = new { line = "Near bus stand", villageCity = "Kaladagi" }, permanentSameAsCurrent = true,
            shares = 10, savingsOpeningDeposit = "500.00", idempotencyKey = Json.Key(),
        });
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        return (clerk, await res.BodyAsync());
    }

    private static object Personal(JsonElement m, int? version = null, string? phone = null, string? name = null, string dob = "1975-08-10") => new
    {
        version = version ?? m.GetProperty("version").GetInt32(),
        nameEn = name ?? m.GetProperty("nameEn").GetString(), nameKn = "ಗಂಗವ್ವ ಹಡಿಮನಿ", fatherOrSpouse = "Yamanappa", motherName = "Basavva",
        gender = "F", dateOfBirth = dob, maritalStatus = "WIDOWED", occupation = "Tailor",
        phone = phone ?? m.GetProperty("phone").GetString(), aadhaarLast4 = "1234",
    };

    [Fact]
    public async Task Personal_details_are_saved_versioned_and_logged_field_by_field()
    {
        var (clerk, m) = await NewMemberAsync();
        var id = m.GetProperty("id").GetInt64();
        var newPhone = Phone();

        var res = await clerk.PutAsJsonAsync($"/api/members/{id}/personal", Personal(m, phone: newPhone, name: "Gangavva Y Hadimani"));
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var after = await res.BodyAsync();
        Assert.Equal(m.GetProperty("version").GetInt32() + 1, after.GetProperty("version").GetInt32());
        Assert.Equal(newPhone, after.GetProperty("phone").GetString());
        Assert.Equal("Basavva", after.GetProperty("motherName").GetString());
        Assert.All(after.GetProperty("accounts").EnumerateArray(), a => Assert.Equal("Gangavva Y Hadimani", a.GetProperty("ownerName").GetString()));

        var log = (await (await clerk.GetAsync($"/api/members/{id}/activity")).BodyAsync()).EnumerateArray().First();
        Assert.Equal("MEMBER_UPDATED", log.GetProperty("action").GetString());
        Assert.Equal("PERSONAL", log.GetProperty("section").GetString());
        var phone = log.GetProperty("changes").EnumerateArray().Single(c => c.GetProperty("field").GetString() == "phone");
        Assert.Equal(m.GetProperty("phone").GetString(), phone.GetProperty("from").GetString());
        Assert.Equal(newPhone, phone.GetProperty("to").GetString());
    }

    [Fact]
    public async Task An_edit_based_on_an_old_version_is_refused()
    {
        var (clerk, m) = await NewMemberAsync();
        var id = m.GetProperty("id").GetInt64();
        Assert.Equal(HttpStatusCode.OK, (await clerk.PutAsJsonAsync($"/api/members/{id}/personal", Personal(m))).StatusCode);
        var stale = await clerk.PutAsJsonAsync($"/api/members/{id}/personal", Personal(m)); // same old version again
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        Assert.Equal("STALE_MEMBER", (await stale.BodyAsync()).GetProperty("code").GetString());
    }

    [Fact]
    public async Task Edits_use_the_admission_rules_and_need_edit_permission()
    {
        var (clerk, m) = await NewMemberAsync();
        var id = m.GetProperty("id").GetInt64();
        var young = await clerk.PutAsJsonAsync($"/api/members/{id}/personal", Personal(m, dob: "2015-01-01"));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, young.StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await clerk.PutAsJsonAsync($"/api/members/{id}/personal", Personal(m, phone: "12345"))).StatusCode);

        var cashier = await api.LoginAsync("cashier1");
        Assert.Equal(HttpStatusCode.Forbidden, (await cashier.PutAsJsonAsync($"/api/members/{id}/personal", Personal(m))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await clerk.PutAsJsonAsync("/api/members/999999/personal", Personal(m))).StatusCode);
    }

    [Fact]
    public async Task Family_and_nominees_are_replaced_and_must_total_100()
    {
        var (clerk, m) = await NewMemberAsync();
        var id = m.GetProperty("id").GetInt64();
        var v = m.GetProperty("version").GetInt32();

        var bad = await clerk.PutAsJsonAsync($"/api/members/{id}/family", new
        {
            version = v,
            family = new object[] { new { name = "Ravi", relationship = "Son", isDependent = false, isNominee = true, nomineePercent = 70 } },
        });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, bad.StatusCode);

        var ok = await (await clerk.PutAsJsonAsync($"/api/members/{id}/family", new
        {
            version = v,
            family = new object[]
            {
                new { name = "Ravi", relationship = "Son", age = 30, isDependent = false, isNominee = true, nomineePercent = 70 },
                new { name = "Laxmi", relationship = "Daughter", age = 26, isDependent = false, isNominee = true, nomineePercent = 30 },
            },
        })).BodyAsync();
        Assert.Equal(2, ok.GetProperty("family").GetArrayLength());

        var cleared = await (await clerk.PutAsJsonAsync($"/api/members/{id}/family", new { version = v + 1, family = Array.Empty<object>() })).BodyAsync();
        Assert.Equal(0, cleared.GetProperty("family").GetArrayLength());
    }

    [Fact]
    public async Task Bank_can_be_added_changed_without_retyping_the_number_and_removed()
    {
        var (clerk, m) = await NewMemberAsync();
        var id = m.GetProperty("id").GetInt64();
        var v = m.GetProperty("version").GetInt32();

        var noNumber = await clerk.PutAsJsonAsync($"/api/members/{id}/bank", new { version = v, bank = new { bankName = "SBI", holderName = "Gangavva", accountNo = "", ifsc = "SBIN0001234" } });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, noNumber.StatusCode);

        var added = await (await clerk.PutAsJsonAsync($"/api/members/{id}/bank", new { version = v, bank = new { bankName = "SBI", holderName = "Gangavva", accountNo = "30011112222", ifsc = "SBIN0001234" } })).BodyAsync();
        Assert.Equal("XXXX2222", added.GetProperty("bank").GetProperty("accountNoMasked").GetString());

        var changed = await (await clerk.PutAsJsonAsync($"/api/members/{id}/bank", new { version = v + 1, bank = new { bankName = "SBI Kaladagi", holderName = "Gangavva", accountNo = "", ifsc = "SBIN0009999" } })).BodyAsync();
        Assert.Equal("XXXX2222", changed.GetProperty("bank").GetProperty("accountNoMasked").GetString());
        Assert.Equal("SBIN0009999", changed.GetProperty("bank").GetProperty("ifsc").GetString());

        var removed = await (await clerk.PutAsJsonAsync($"/api/members/{id}/bank", new { version = v + 2, bank = (object?)null })).BodyAsync();
        Assert.Equal(JsonValueKind.Null, removed.GetProperty("bank").ValueKind);
    }

    [Fact]
    public async Task Addresses_and_references_can_be_updated()
    {
        var (clerk, m) = await NewMemberAsync();
        var id = m.GetProperty("id").GetInt64();
        var v = m.GetProperty("version").GetInt32();

        var addr = await (await clerk.PutAsJsonAsync($"/api/members/{id}/addresses", new
        {
            version = v,
            current = new { line = "House 7, Market road", villageCity = "Kaladagi", district = "Bagalkot", pin = "587204" },
            permanentSameAsCurrent = false,
            permanent = new { line = "Old house", villageCity = "Arakeri", pin = "587116" },
        })).BodyAsync();
        var kinds = addr.GetProperty("addresses").EnumerateArray().ToDictionary(a => a.GetProperty("kind").GetString()!, a => a);
        Assert.Equal("House 7, Market road", kinds["CURRENT"].GetProperty("line").GetString());
        Assert.False(kinds["PERMANENT"].GetProperty("sameAsCurrent").GetBoolean());

        var badPin = await clerk.PutAsJsonAsync($"/api/members/{id}/addresses", new { version = v + 1, current = new { line = "x", villageCity = "y", pin = "12" }, permanentSameAsCurrent = true });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, badPin.StatusCode);

        var refs = await (await clerk.PutAsJsonAsync($"/api/members/{id}/references", new
        {
            version = v + 1, references = new object[] { new { name = "Mallappa", phone = "9888877777", relationship = "Neighbour" } },
        })).BodyAsync();
        Assert.Equal(1, refs.GetProperty("references").GetArrayLength());
    }
}

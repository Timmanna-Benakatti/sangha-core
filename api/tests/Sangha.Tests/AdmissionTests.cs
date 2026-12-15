using System.Net;
using System.Net.Http.Json;

namespace Sangha.Tests;

public sealed class AdmissionTests(AdmissionFixture api) : IClassFixture<AdmissionFixture>
{
    // A real 1x1 PNG, so the server's file-type check sees genuine image bytes
    private const string TinyPng = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg==";

    private static Dictionary<string, object?> Valid(string phone, string? key = null) => new()
    {
        ["nameEn"] = "Shivappa Hosamani",
        ["nameKn"] = "ಶಿವಪ್ಪ ಹೊಸಮನಿ",
        ["fatherOrSpouse"] = "Basappa",
        ["gender"] = "M",
        ["dateOfBirth"] = "1980-06-15",
        ["phone"] = phone,
        ["joinedOn"] = "2026-10-30",
        ["currentAddress"] = new { line = "House 12, Temple Street", villageCity = "Kaladagi", taluk = "Bagalkot", district = "Bagalkot", pin = "587204", residenceType = "OWN" },
        ["permanentSameAsCurrent"] = true,
        ["shares"] = 10,
        ["savingsOpeningDeposit"] = "1000.00",
        ["idempotencyKey"] = key ?? Json.Key(),
    };

    private static string Phone() => "9" + Random.Shared.NextInt64(100_000_000, 999_999_999);

    [Fact]
    public async Task Full_profile_is_saved_with_family_documents_references_and_bank()
    {
        var clerk = await api.LoginAsync("clerk1");
        var req = Valid(Phone());
        req["motherName"] = "Gowramma";
        req["maritalStatus"] = "MARRIED";
        req["occupation"] = "Farmer";
        req["aadhaarLast4"] = "4821";
        req["family"] = new object[]
        {
            new { name = "Shantamma", relationship = "Wife", age = 40, isDependent = false, isNominee = true, nomineePercent = 60 },
            new { name = "Ravi", relationship = "Son", age = 15, isDependent = true, isNominee = true, nomineePercent = 40 },
        };
        req["documents"] = new object[]
        {
            new { kind = "PHOTO", contentType = "image/png", base64 = TinyPng },
            new { kind = "AADHAAR", contentType = "image/png", base64 = TinyPng, aadhaarMasked = true },
        };
        req["references"] = new object[] { new { name = "Mallappa", phone = "9888877777", relationship = "Neighbour" } };
        req["bank"] = new { bankName = "SBI Kaladagi", holderName = "Shivappa Hosamani", accountNo = "30012345678", ifsc = "SBIN0001234" };

        var res = await clerk.PostAsJsonAsync("/api/members", req);
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        var m = await res.BodyAsync();
        Assert.Equal(2, m.GetProperty("family").GetArrayLength());
        Assert.Equal(2, m.GetProperty("addresses").GetArrayLength());
        Assert.Equal("XXXX5678", m.GetProperty("bank").GetProperty("accountNoMasked").GetString());
        Assert.Contains("PHOTO", m.GetProperty("documents").EnumerateArray().Select(d => d.GetString()));
        Assert.True(m.GetProperty("profilePercent").GetInt32() >= 70);

        var photo = await clerk.GetAsync($"/api/members/{m.GetProperty("id").GetInt64()}/documents/photo");
        Assert.Equal(HttpStatusCode.OK, photo.StatusCode);
        Assert.Equal("image/png", photo.Content.Headers.ContentType!.MediaType);
    }

    [Fact]
    public async Task Admission_needs_the_essentials()
    {
        var clerk = await api.LoginAsync("clerk1");
        var res = await clerk.PostAsJsonAsync("/api/members", new { nameEn = "Test", joinedOn = "2026-10-30", shares = 10, idempotencyKey = Json.Key() });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, res.StatusCode);
        var detail = (await res.BodyAsync()).GetProperty("detail").GetString()!;
        Assert.Contains("father or spouse", detail);
        Assert.Contains("date of birth", detail);
        Assert.Contains("mobile", detail);
        Assert.Contains("current address", detail);
    }

    [Fact]
    public async Task Share_count_is_checked_against_the_product()
    {
        var clerk = await api.LoginAsync("clerk1");
        var req = Valid(Phone());
        req["shares"] = 2;
        var res = await clerk.PostAsJsonAsync("/api/members", req);
        Assert.Equal("SHARES_OUT_OF_RANGE", (await res.BodyAsync()).GetProperty("code").GetString());
    }

    [Fact]
    public async Task Unmasked_aadhaar_image_is_refused()
    {
        var clerk = await api.LoginAsync("clerk1");
        var req = Valid(Phone());
        req["documents"] = new object[] { new { kind = "AADHAAR", contentType = "image/png", base64 = TinyPng, aadhaarMasked = false } };
        var res = await clerk.PostAsJsonAsync("/api/members", req);
        Assert.Contains("first 8 digits", (await res.BodyAsync()).GetProperty("detail").GetString());
    }

    [Fact]
    public async Task A_file_that_is_not_really_an_image_is_refused()
    {
        var clerk = await api.LoginAsync("clerk1");
        var req = Valid(Phone());
        req["documents"] = new object[] { new { kind = "PHOTO", contentType = "image/jpeg", base64 = Convert.ToBase64String("not an image"u8.ToArray()) } };
        var res = await clerk.PostAsJsonAsync("/api/members", req);
        Assert.Contains("JPG, PNG or WEBP", (await res.BodyAsync()).GetProperty("detail").GetString());
    }

    [Fact]
    public async Task Nominee_shares_must_add_up_to_100()
    {
        var clerk = await api.LoginAsync("clerk1");
        var req = Valid(Phone());
        req["family"] = new object[] { new { name = "Shantamma", relationship = "Wife", isNominee = true, nomineePercent = 50 } };
        var res = await clerk.PostAsJsonAsync("/api/members", req);
        Assert.Contains("100%", (await res.BodyAsync()).GetProperty("detail").GetString());
    }

    [Fact]
    public async Task Bank_ifsc_is_checked()
    {
        var clerk = await api.LoginAsync("clerk1");
        var req = Valid(Phone());
        req["bank"] = new { bankName = "SBI", holderName = "Shivappa", accountNo = "30012345678", ifsc = "SBI123" };
        var res = await clerk.PostAsJsonAsync("/api/members", req);
        Assert.Contains("IFSC", (await res.BodyAsync()).GetProperty("detail").GetString());
    }

    [Fact]
    public async Task Duplicate_check_finds_the_same_mobile()
    {
        var clerk = await api.LoginAsync("clerk1");
        var phone = Phone();
        Assert.Equal(HttpStatusCode.Created, (await clerk.PostAsJsonAsync("/api/members", Valid(phone))).StatusCode);

        var matches = (await (await clerk.GetAsync($"/api/members/duplicates?phone={phone}")).BodyAsync()).EnumerateArray().ToList();
        Assert.Single(matches);
        Assert.Equal("PHONE", matches[0].GetProperty("reason").GetString());

        var none = await (await clerk.GetAsync("/api/members/duplicates?phone=6000000000")).BodyAsync();
        Assert.Equal(0, none.GetArrayLength());
    }

    [Fact]
    public async Task Retrying_an_admission_does_not_create_a_second_member()
    {
        var clerk = await api.LoginAsync("clerk1");
        var key = Json.Key();
        var phone = Phone();
        var first = await (await clerk.PostAsJsonAsync("/api/members", Valid(phone, key))).BodyAsync();
        var second = await (await clerk.PostAsJsonAsync("/api/members", Valid(phone, key))).BodyAsync();
        Assert.Equal(first.GetProperty("memberNo").GetString(), second.GetProperty("memberNo").GetString());

        var tb = await (await clerk.GetAsync("/api/reports/trial-balance")).BodyAsync();
        Assert.Equal(tb.Money("totalDebit"), tb.Money("totalCredit"));
    }
}

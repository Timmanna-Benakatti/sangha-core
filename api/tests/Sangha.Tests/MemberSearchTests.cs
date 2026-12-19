using System.Net.Http.Json;
using System.Text.Json;

namespace Sangha.Tests;

public sealed class MemberSearchFixture : ApiFixture { protected override string Code => "test-member-search"; }

/// <summary>Search as you type: part of a name, the last four digits of Aadhaar, part of the mobile number, the member number without zeros.</summary>
public sealed class MemberSearchTests(MemberSearchFixture api) : IClassFixture<MemberSearchFixture>
{
    private static object Member(string name, string? nameKn, string father, string phone, string aadhaar) => new
    {
        nameEn = name, nameKn, fatherOrSpouse = father, gender = "F", dateOfBirth = "1985-03-03", phone, aadhaarLast4 = aadhaar,
        joinedOn = "2026-10-30", currentAddress = new { line = "Ward 7", villageCity = "Hunagund" }, permanentSameAsCurrent = true,
        shares = 10, idempotencyKey = Json.Key(),
    };

    private static async Task<List<JsonElement>> FindAsync(HttpClient c, string q) =>
        (await (await c.GetAsync($"/api/members?q={Uri.EscapeDataString(q)}&pageSize=20")).BodyAsync()).GetProperty("items").EnumerateArray().ToList();

    [Fact]
    public async Task Members_are_found_by_part_of_a_name_aadhaar_last_four_mobile_and_number()
    {
        var clerk = await api.LoginAsync("clerk1");
        var a = await (await clerk.PostAsJsonAsync("/api/members", Member("Sushila Kattimani", "ಸುಶೀಲಾ ಕಟ್ಟಿಮನಿ", "Ramappa", "9811122233", "4821"))).BodyAsync();
        await clerk.PostAsJsonAsync("/api/members", Member("Annapurna Susheelendra", null, "Basappa", "9822233344", "1190"));
        var no = a.GetProperty("memberNo").GetString()!;

        // First three letters: names that start with them come before names that only contain them
        var sus = await FindAsync(clerk, "Sus");
        Assert.Equal("Sushila Kattimani", sus[0].GetProperty("nameEn").GetString());
        Assert.Contains(sus, m => m.GetProperty("nameEn").GetString() == "Annapurna Susheelendra");

        // Kannada name, father's name
        Assert.Contains(await FindAsync(clerk, "ಸುಶೀ"), m => m.GetProperty("memberNo").GetString() == no);
        var byFather = await FindAsync(clerk, "Ramap");
        Assert.Contains(byFather, m => m.GetProperty("memberNo").GetString() == no && m.GetProperty("matchedOn").GetString() == "FATHER");

        // Last four digits of Aadhaar, said so in the hit
        var byAadhaar = await FindAsync(clerk, "4821");
        var hit = Assert.Single(byAadhaar);
        Assert.Equal(no, hit.GetProperty("memberNo").GetString());
        Assert.Equal("AADHAAR", hit.GetProperty("matchedOn").GetString());
        Assert.Equal("4821", hit.GetProperty("aadhaarLast4").GetString());

        // Part of the mobile number, and the member number without its zeros
        Assert.Contains(await FindAsync(clerk, "1112223"), m => m.GetProperty("memberNo").GetString() == no && m.GetProperty("matchedOn").GetString() == "PHONE");
        var digits = no[(no.LastIndexOf('-') + 1)..].TrimStart('0');
        Assert.Equal(no, (await FindAsync(clerk, digits))[0].GetProperty("memberNo").GetString());
        Assert.Equal("Hunagund", (await FindAsync(clerk, "Sushila"))[0].GetProperty("village").GetString());

        // No savings account yet: none reported (the counter offers only members who have one)
        Assert.Equal(JsonValueKind.Null, (await FindAsync(clerk, "Sushila"))[0].GetProperty("savingsAccountNo").ValueKind);
        var ravi = (await FindAsync(clerk, "M-KLD-000001"))[0];
        Assert.StartsWith("SB-", ravi.GetProperty("savingsAccountNo").GetString());
    }
}

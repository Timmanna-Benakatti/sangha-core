using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Sangha.Tests;

/// <summary>The sangha's letterhead details, who may change what, and the logo.</summary>
public sealed class SanghaProfileTests(ProfileFixture api) : IClassFixture<ProfileFixture>
{
    private static object Update(JsonElement p, Action<Dictionary<string, object?>> change)
    {
        var d = new Dictionary<string, object?>
        {
            ["nameEn"] = p.GetProperty("nameEn").GetString(), ["nameKn"] = p.GetProperty("nameKn").GetString(),
            ["registeredAct"] = p.GetProperty("registeredAct").GetString(),
            ["registrationNo"] = p.GetProperty("registrationNo").ValueKind == JsonValueKind.String ? p.GetProperty("registrationNo").GetString() : null,
            ["registeredOn"] = p.GetProperty("registeredOn").ValueKind == JsonValueKind.String ? p.GetProperty("registeredOn").GetString() : null,
            ["addressEn"] = "Main road, Kaladagi", ["addressKn"] = "ಮುಖ್ಯ ರಸ್ತೆ, ಕಲಾದಗಿ", ["pinCode"] = "587204",
            ["phone"] = "08354 250123", ["email"] = "Office@SadguruSai.in", ["pan"] = "aabas1234c", ["tan"] = null,
        };
        change(d);
        return d;
    }

    [Fact]
    public async Task Managers_keep_contact_details_and_only_administrators_the_legal_identity()
    {
        var manager = await api.LoginAsync("manager1");
        var profile = await (await manager.GetAsync("/api/settings/profile")).BodyAsync();

        var res = await manager.PutAsJsonAsync("/api/settings/profile", Update(profile, _ => { }));
        var saved = await res.BodyAsync();
        Assert.True(res.IsSuccessStatusCode, saved.ToString());
        Assert.Equal("office@sadgurusai.in", saved.GetProperty("email").GetString());
        Assert.Equal("AABAS1234C", saved.GetProperty("pan").GetString());

        Assert.Equal(HttpStatusCode.Forbidden, (await manager.PutAsJsonAsync("/api/settings/profile", Update(profile, d => d["registrationNo"] = "BGK/123"))).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await manager.PutAsJsonAsync("/api/settings/profile", Update(profile, d => d["pinCode"] = "58720"))).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await manager.PutAsJsonAsync("/api/settings/profile", Update(profile, d => d["pan"] = "1234"))).StatusCode);

        var admin = await api.LoginAsync("admin");
        var byAdmin = await admin.PutAsJsonAsync("/api/settings/profile", Update(profile, d => { d["registrationNo"] = "BGK/RSR/123/2019-20"; d["registeredOn"] = "2019-08-14"; }));
        Assert.Equal("BGK/RSR/123/2019-20", (await byAdmin.BodyAsync()).GetProperty("registrationNo").GetString());

        // The receipt letterhead reads the same details
        var log = await (await admin.GetAsync("/api/audit?category=SETTINGS")).BodyAsync();
        Assert.Contains(log.GetProperty("items").EnumerateArray(), i => i.GetProperty("details").GetString()!.Contains("registrationNo"));

        var clerk = await api.LoginAsync("clerk1");
        Assert.Equal(HttpStatusCode.OK, (await clerk.GetAsync("/api/settings/profile")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await clerk.PutAsJsonAsync("/api/settings/profile", Update(profile, _ => { }))).StatusCode);
    }

    [Fact]
    public async Task Managers_keep_their_own_branch_and_cannot_rename_it()
    {
        var manager = await api.LoginAsync("manager1");
        var ok = await manager.PutAsJsonAsync("/api/settings/branches/1", new { nameEn = "Kaladagi (Head office)", nameKn = "ಕಲಾದಗಿ (ಪ್ರಧಾನ ಕಚೇರಿ)", addressEn = "Near bus stand, Kaladagi", pinCode = "587204", phone = "9448012345" });
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        var branch = (await ok.BodyAsync()).GetProperty("branches").EnumerateArray().First(b => b.GetProperty("id").GetInt64() == 1);
        Assert.Equal("9448012345", branch.GetProperty("phone").GetString());

        Assert.Equal(HttpStatusCode.Forbidden, (await manager.PutAsJsonAsync("/api/settings/branches/1", new { nameEn = "Kaladagi main", nameKn = "ಕಲಾದಗಿ" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await manager.PutAsJsonAsync("/api/settings/branches/2", new { nameEn = "Demo branch 2", nameKn = "ಡೆಮೊ ಶಾಖೆ 2", phone = "9448000000" })).StatusCode);
        var admin = await api.LoginAsync("admin");
        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsJsonAsync("/api/settings/branches/2", new { nameEn = "Bagalkot branch", nameKn = "ಬಾಗಲಕೋಟೆ ಶಾಖೆ" })).StatusCode);
    }

    [Fact]
    public async Task Logo_is_a_small_real_image_and_can_be_removed()
    {
        var manager = await api.LoginAsync("manager1");
        // 1x1 transparent PNG
        const string png = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNkYAAAAAYAAjCB0C8AAAAASUVORK5CYII=";
        var res = await manager.PutAsJsonAsync("/api/settings/profile/logo", new { contentType = "image/png", base64 = png });
        Assert.True((await res.BodyAsync()).GetProperty("hasLogo").GetBoolean());
        var logo = await manager.GetAsync("/api/settings/profile/logo");
        Assert.Equal("image/png", logo.Content.Headers.ContentType!.MediaType);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await manager.PutAsJsonAsync("/api/settings/profile/logo", new { contentType = "image/png", base64 = Convert.ToBase64String("not an image"u8.ToArray()) })).StatusCode);
        Assert.False((await (await manager.DeleteAsync("/api/settings/profile/logo")).BodyAsync()).GetProperty("hasLogo").GetBoolean());
        Assert.Equal(HttpStatusCode.NotFound, (await manager.GetAsync("/api/settings/profile/logo")).StatusCode);
    }
}

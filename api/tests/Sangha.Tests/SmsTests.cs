using Sangha.Api.Infrastructure;
using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Dapper;
using Npgsql;
using Sangha.Core.Data;
using Sangha.Api.Sms;
using Sangha.Core.Sms;

namespace Sangha.Tests;

public sealed class SmsTextTests
{
    [Fact]
    public void Variables_are_filled_in_order_and_cleaned()
    {
        var body = "Rs {#numeric#} credited to your savings a/c XX{#numeric#}. Balance Rs {#numeric#}. -{sangha}";
        var text = SmsText.Render(body, ["amount", "account", "balance"],
            new Dictionary<string, string> { ["amount"] = SmsText.Rupees(1250.50m), ["account"] = SmsText.Last4("SB-KLD-000123"), ["balance"] = "9,000" },
            "08350123456", "Sadguru Sai Sangha, Kaladagi");
        Assert.Equal("Rs 1251 credited to your savings a/c XX0123. Balance Rs 9000. -Sadguru Sai Sangha, Kaladagi", text);
        Assert.Equal("Call [office number] -[sangha name]", SmsText.ToRegister("Call {office} -{sangha}", null, " "));
        Assert.Equal("05Jan2027", SmsText.Day(new DateOnly(2027, 1, 5)));
        Assert.Equal("due 05Jan2027", SmsText.Render("due {#alphanumeric#}", ["date"], new Dictionary<string, string> { ["date"] = "05-Jan 2027" }, null, null));
    }

    [Theory]
    [InlineData("9845012345", "9845012345")]
    [InlineData("+91 98450 12345", "9845012345")]
    [InlineData("09845012345", null)]
    [InlineData("5845012345", null)]
    [InlineData("08350-123456", null)]
    [InlineData(null, null)]
    public void Mobile_numbers(string? input, string? expected) => Assert.Equal(expected, SmsText.Mobile(input));

    [Fact]
    public void Kannada_is_billed_by_67_letters()
    {
        Assert.Equal(1, SmsText.Parts(new string('a', 160)));
        Assert.Equal(2, SmsText.Parts(new string('a', 161)));
        Assert.Equal(1, SmsText.Parts(new string('ಕ', 70)));
        Assert.Equal(2, SmsText.Parts(new string('ಕ', 134)));
        Assert.Equal(3, SmsText.Parts(new string('ಕ', 135)));
    }

    [Fact]
    public void Gateway_address_is_filled_and_encoded()
    {
        var url = HttpSmsGateway.BuildUrl(new SmsService.GatewayConfig("https://sms.example.in/send?k={key}&s={header}&to={mobile91}&t={template}&u={unicode}&m={text}", "a b", "SDGSAI", "1"),
            new SmsOutgoing(1, "9845012345", "ರೂ.500 & more", "1107000000000001", 0));
        Assert.Equal("https://sms.example.in/send?k=a%20b&s=SDGSAI&to=919845012345&t=1107000000000001&u=1&m=%E0%B2%B0%E0%B3%82.500%20%26%20more", url);
    }
}

public sealed class FakeSmsGateway : ISmsGateway
{
    public ConcurrentQueue<string> Sent { get; } = new();
    public bool Fail { get; set; }
    public Task<(bool Ok, string Reply)> SendAsync(SmsService.GatewayConfig gateway, SmsOutgoing message, CancellationToken ct)
    {
        if (Fail) return Task.FromResult((false, "500 gateway down"));
        Sent.Enqueue(HttpSmsGateway.BuildUrl(gateway, message));
        return Task.FromResult((true, "200 OK"));
    }
}

public sealed class SmsFixture : ApiFixture
{
    protected override string Code => "test-sms";
    public FakeSmsGateway Gateway { get; } = new();
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseSetting("Sms:Enabled", "false");
        builder.ConfigureTestServices(s => s.AddSingleton<ISmsGateway>(Gateway));
    }
}

public sealed class SmsTests(SmsFixture api) : IClassFixture<SmsFixture>
{
    private static string Today => SmsService.TodayInIndia(DateTimeOffset.UtcNow).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static object Settings(string mode, string? url = null, string? key = null) => new
    {
        mode, entityId = "1201161234567890123", header = "SDGSAI", officePhone = "08350123456",
        shortNameEn = "Sadguru Sai Sangha, Kaladagi", shortNameKn = "ಸದ್ಗುರು ಸಾಯಿ ಸಂಘ, ಕಲಾದಗಿ",
        gatewayUrl = url, gatewayKey = key, reminderTime = "09:30", loanDueDays = 3, rdDueDays = 3, fdDays = 7, overdueAfterDays = 7, overdueEveryDays = 30,
    };

    private static async Task<JsonElement> RunAsync(HttpClient admin)
    {
        await Task.Delay(2500); // messages are made from vouchers at least 2 seconds old
        return await (await admin.PostAsync("/api/sms/run", null)).BodyAsync();
    }

    private static async Task<List<JsonElement>> MessagesAsync(HttpClient admin) =>
        (await (await admin.GetAsync($"/api/sms/messages?from={Today}&to={Today}")).BodyAsync()).GetProperty("items").EnumerateArray().ToList();

    [Fact]
    public async Task Vouchers_become_messages_recorded_then_sent_with_member_choices()
    {
        var admin = await api.LoginAsync("admin");
        var cashier = await api.LoginAsync("cashier1");
        var clerk = await api.LoginAsync("clerk1");

        // Off at first; a clerk cannot open the settings
        var res0 = await admin.GetAsync("/api/sms/settings");
        var s = await res0.BodyAsync();
        Assert.True(res0.IsSuccessStatusCode, s.ToString());
        Assert.Equal("OFF", s.GetProperty("mode").GetString());
        Assert.Equal(HttpStatusCode.Forbidden, (await clerk.GetAsync("/api/sms/settings")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await cashier.PostAsJsonAsync("/api/accounts/SB-KLD-000001/deposits", new { amount = "100.00", idempotencyKey = Json.Key() })).StatusCode);

        // Record only, until DLT is done: messages are written, not sent. What happened before is not messaged.
        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsJsonAsync("/api/sms/settings", Settings("RECORD"))).StatusCode);
        Assert.Equal("NOT_READY", await (await admin.PutAsJsonAsync("/api/sms/settings", Settings("SEND", "https://sms.example.in/send?to={mobile}&m={text}"))).CodeAsync());

        Assert.Equal(HttpStatusCode.OK, (await clerk.PutAsJsonAsync("/api/members/1/sms", new { lang = "en", stopped = Array.Empty<string>() })).StatusCode);
        await Task.Delay(1000);
        Assert.Equal(HttpStatusCode.OK, (await cashier.PostAsJsonAsync("/api/accounts/SB-KLD-000001/deposits", new { amount = "1250.50", idempotencyKey = Json.Key() })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await cashier.PostAsJsonAsync("/api/accounts/SB-KLD-000003/withdrawals", new { amount = "200.00", idempotencyKey = Json.Key() })).StatusCode);
        var run = await RunAsync(admin);
        Assert.Equal(2, run.GetProperty("made").GetInt32());
        var list = await MessagesAsync(admin);
        Assert.Equal(2, list.Count);
        var credit = list.Single(m => m.GetProperty("code").GetString() == "SAVINGS_CREDIT");
        Assert.Equal("RECORDED", credit.GetProperty("status").GetString());
        Assert.StartsWith("Rs 1251 credited to your savings a/c XX0001. Balance Rs ", credit.GetProperty("text").GetString());
        Assert.EndsWith("-Sadguru Sai Sangha, Kaladagi", credit.GetProperty("text").GetString());
        var debit = list.Single(m => m.GetProperty("code").GetString() == "SAVINGS_DEBIT");
        Assert.StartsWith("ಉಳಿತಾಯ ಖಾತೆ XX0003 ರಿಂದ ರೂ.200 ತೆಗೆಯಲಾಗಿದೆ.", debit.GetProperty("text").GetString());
        Assert.Contains("08350123456", debit.GetProperty("text").GetString());
        // Running again makes nothing twice
        Assert.Equal(0, (await RunAsync(admin)).GetProperty("made").GetInt32());

        // A member may stop deposit messages, not withdrawal messages
        Assert.Equal("VALIDATION", await (await clerk.PutAsJsonAsync("/api/members/1/sms", new { lang = "en", stopped = new[] { "SAVINGS_DEBIT" } })).CodeAsync());
        var prefs = await (await clerk.PutAsJsonAsync("/api/members/1/sms", new { lang = "en", stopped = new[] { "SAVINGS_CREDIT" } })).BodyAsync();
        Assert.True(prefs.GetProperty("mobileOk").GetBoolean());
        Assert.Contains(prefs.GetProperty("choices").EnumerateArray(), c => c.GetProperty("code").GetString() == "SAVINGS_CREDIT" && !c.GetProperty("on").GetBoolean());

        // DLT approved: every template gets its ID, the SMS company is set, sending goes on
        var templates = await (await admin.GetAsync("/api/sms/templates")).BodyAsync();
        Assert.Equal(20, templates.GetArrayLength());
        var n = 0;
        foreach (var t in templates.EnumerateArray())
        {
            Assert.DoesNotContain("[office number]", t.GetProperty("toRegister").GetString());
            Assert.True(t.GetProperty("parts").GetInt32() <= 2);
            Assert.Equal(HttpStatusCode.OK, (await admin.PutAsJsonAsync($"/api/sms/templates/{t.GetProperty("code").GetString()}/{t.GetProperty("lang").GetString()}",
                new { dltTemplateId = $"11070000000000{n++:00}", isActive = true })).StatusCode);
        }
        Assert.Equal("VALIDATION", await (await admin.PutAsJsonAsync("/api/sms/settings", Settings("SEND", "http://sms.example.in/send?to={mobile}&m={text}"))).CodeAsync());
        var on = await (await admin.PutAsJsonAsync("/api/sms/settings", Settings("SEND", "https://sms.example.in/send?k={key}&to={mobile}&t={template}&m={text}", "secret-key"))).BodyAsync();
        Assert.True(on.GetProperty("hasGatewayKey").GetBoolean());
        Assert.False(on.TryGetProperty("gatewayKey", out _));
        Assert.Equal(0, on.GetProperty("problems").GetArrayLength());

        // Member 1 stopped deposit messages; member 2 gets one, sent through the SMS company
        await cashier.PostAsJsonAsync("/api/accounts/SB-KLD-000001/deposits", new { amount = "10.00", idempotencyKey = Json.Key() });
        await cashier.PostAsJsonAsync("/api/accounts/SB-KLD-000002/deposits", new { amount = "20.00", idempotencyKey = Json.Key() });
        run = await RunAsync(admin);
        Assert.Equal(1, run.GetProperty("sent").GetInt32());
        Assert.Contains(api.Gateway.Sent, u => u.Contains("to=9000000002") && u.Contains("k=secret-key") && u.Contains("t=1107000000000"));
        list = await MessagesAsync(admin);
        Assert.Equal("SKIPPED", list.First(m => m.GetProperty("code").GetString() == "SAVINGS_CREDIT" && m.GetProperty("mobile").GetString() == "9000000001"
            && m.GetProperty("status").GetString() != "RECORDED").GetProperty("status").GetString());

        // The SMS company is down: the message waits and is tried again
        api.Gateway.Fail = true;
        await cashier.PostAsJsonAsync("/api/accounts/SB-KLD-000002/deposits", new { amount = "30.00", idempotencyKey = Json.Key() });
        run = await RunAsync(admin);
        Assert.Equal(1, run.GetProperty("failed").GetInt32());
        var waiting = (await MessagesAsync(admin)).First(m => m.GetProperty("mobile").GetString() == "9000000002");
        Assert.Equal("QUEUED", waiting.GetProperty("status").GetString());
        Assert.Equal(1, waiting.GetProperty("attempts").GetInt32());
        // ...and the log says which message, to which number (last four digits only), and what the company answered
        var logged = api.Services.GetRequiredService<RecentLog>().Snapshot().First(e => e.Message.Contains("not accepted, attempt 1 of 3"));
        Assert.Equal("Warning", logged.Level);
        Assert.Contains("xxxxxx0002", logged.Message);
        Assert.DoesNotContain("9000000002", logged.Message);
        Assert.Equal("test-sms", logged.Sangha);
        api.Gateway.Fail = false;

        // A test message to the admin's own phone
        var test = await (await admin.PostAsJsonAsync("/api/sms/test", new { mobile = "98450 12345", code = "PIGMY_COLLECT", lang = "kn" })).BodyAsync();
        Assert.True(test.GetProperty("isTest").GetBoolean());
        Assert.Contains(api.Gateway.Sent, u => u.Contains("to=9845012345"));

        // An FD maturing in 7 days gets one reminder, however often the outbox runs that day (member 1 reads English)
        var fd = await (await cashier.PostAsJsonAsync("/api/fd", new { memberId = 1, schemeCode = "REG", amount = "20000.00", months = 12, days = (int?)null, source = "CASH", idempotencyKey = Json.Key() })).BodyAsync();
        var fdNo = fd.GetProperty("accountNo").GetString();
        var matures = SmsService.TodayInIndia(DateTimeOffset.UtcNow).AddDays(7);
        var db = api.Services.GetRequiredService<Db>();
        await using (var c = new NpgsqlConnection(db.TenantConnectionString("sangha_test_sms")))
        {
            await c.ExecuteAsync("UPDATE fd_account f SET maturity_date = @d FROM sub_account s WHERE s.id = f.sub_account_id AND s.account_no = @fdNo", new { d = matures, fdNo });
            await c.ExecuteAsync("UPDATE sms_settings SET reminders_on = NULL");
        }
        run = await RunAsync(admin);
        Assert.Equal(1, run.GetProperty("reminders").GetInt32());
        var reminder = (await MessagesAsync(admin)).Single(m => m.GetProperty("code").GetString() == "FD_MATURITY");
        Assert.Contains($"matures on {SmsText.Day(matures)} for Rs ", reminder.GetProperty("text").GetString());
        Assert.Equal(0, (await RunAsync(admin)).GetProperty("reminders").GetInt32());
        Assert.Equal(HttpStatusCode.Forbidden, (await clerk.PostAsync("/api/sms/run", null)).StatusCode);
    }
}

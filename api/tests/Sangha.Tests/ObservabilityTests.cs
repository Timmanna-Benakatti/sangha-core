using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Sangha.Api.Infrastructure;

namespace Sangha.Tests;

public sealed class ObservabilityFixture : ApiFixture { protected override string Code => "test-logs"; }

/// <summary>Every failure can be found from what the user saw: a reference on screen, the same reference in the logs.</summary>
public sealed class ObservabilityTests(ObservabilityFixture api) : IClassFixture<ObservabilityFixture>
{
    [Fact]
    public async Task Refusals_and_failures_carry_a_reference_that_finds_them_in_the_log()
    {
        var clerk = await api.LoginAsync("clerk1");
        var admin = await api.LoginAsync("admin");

        // A refusal answers with a reference (body and header) and is logged with the reason, sangha and user
        var refused = await clerk.PostAsJsonAsync("/api/accounts/SB-KLD-000002/withdrawals", new { amount = "99999999.00", idempotencyKey = Json.Key() });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, refused.StatusCode);
        var body = await refused.BodyAsync();
        var reference = body.GetProperty("ref").GetString()!;
        Assert.Matches("^[0-9A-F]{8}$", reference);
        Assert.Equal(reference, refused.Headers.GetValues("X-Ref").Single());

        // Not allowed: the clerk cannot read the System log, and that refusal is a warning the admin sees there
        var denied = await clerk.GetAsync("/api/system/log");
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        var deniedRef = (await denied.BodyAsync()).GetProperty("ref").GetString()!;

        // A crash in the browser is reported, gets its own reference and lands in the log with the user
        var report = await clerk.PostAsJsonAsync("/api/client-errors", new
        {
            kind = "crash", message = "Cannot read properties of undefined (reading 'balance')",
            stack = "at Counter (Counter.tsx:120)", page = "/counter?account=SB-KLD-000002", @ref = reference,
        });
        Assert.Equal(HttpStatusCode.OK, report.StatusCode);
        var reportRef = (await report.BodyAsync()).GetProperty("ref").GetString()!;

        var log = await (await admin.GetAsync("/api/system/log")).BodyAsync();
        var items = log.GetProperty("items").EnumerateArray().ToList();
        var crash = items.First(e => e.GetProperty("ref").GetString() == reportRef);
        Assert.Contains("Cannot read properties of undefined", crash.GetProperty("message").GetString());
        Assert.Contains(reference, crash.GetProperty("message").GetString());
        Assert.Equal("test-logs", crash.GetProperty("sangha").GetString());
        var forbidden = items.First(e => e.GetProperty("ref").GetString() == deniedRef);
        Assert.Contains("FORBIDDEN", forbidden.GetProperty("message").GetString());

        // Searching by the reference a user read out finds that entry alone
        var found = await (await admin.GetAsync($"/api/system/log?q={deniedRef}")).BodyAsync();
        Assert.Single(found.GetProperty("items").EnumerateArray());

        // Errors only leaves the warnings out
        var errorsOnly = await (await admin.GetAsync("/api/system/log?level=error")).BodyAsync();
        Assert.DoesNotContain(errorsOnly.GetProperty("items").EnumerateArray(), e => e.GetProperty("level").GetString() == "Warning");

        // The refusal is in the daily file too, as JSON with its reference, route, code, sangha and user
        await Task.Delay(1500);
        var folder = Path.Combine(Path.GetTempPath(), "sangha-test-logs", "test-logs");
        var line = Directory.GetFiles(folder, "sangha-*.log").SelectMany(f =>
        {
            using var s = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var r = new StreamReader(s);
            return r.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries).ToList();
        }).Select(l => JsonDocument.Parse(l).RootElement).First(e => e.TryGetProperty("Ref", out var r) && r.GetString() == reference
            && e.GetProperty("category").GetString()!.Contains("RequestLog"));
        Assert.Equal("MIN_BALANCE", line.GetProperty("Code").GetString());
        Assert.Equal("/api/accounts/{accountNo}/withdrawals", line.GetProperty("Route").GetString());
        Assert.Equal("test-logs", line.GetProperty("Sangha").GetString());
        Assert.Equal("1", line.GetProperty("Branch").GetString());

        // Nothing personal from the request is written: no amounts typed, no query strings
        Assert.DoesNotContain("99999999", line.GetRawText());
        Assert.NotNull(api.Services.GetRequiredService<RecentLog>());
    }
}

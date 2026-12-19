using Dapper;
using Sangha.Core.Data;
using Sangha.Core.Sms;

namespace Sangha.Api.Sms;

public sealed class SmsOptions
{
    /// <summary>Runs the outbox in the background. Tests switch it off and run it by hand.</summary>
    public bool Enabled { get; set; } = true;
    public int EverySeconds { get; set; } = 30;
}

/// <summary>Hands one message to the sangha's SMS company.</summary>
public interface ISmsGateway
{
    Task<(bool Ok, string Reply)> SendAsync(SmsService.GatewayConfig gateway, SmsOutgoing message, CancellationToken ct);
}

/// <summary>
/// Works with any SMS company that takes a message as one HTTPS address (MSG91, Fast2SMS, Textlocal and most others in India).
/// The address has {placeholders}: {key} {header} {entity} {template} {mobile} (10 digits) {mobile91} {text} {unicode} (1 or 0).
/// A reply that is not 2xx, or that mentions an error, counts as a failure.
/// </summary>
public sealed class HttpSmsGateway(IHttpClientFactory http) : ISmsGateway
{
    public static string BuildUrl(SmsService.GatewayConfig g, SmsOutgoing m)
    {
        string E(string? v) => Uri.EscapeDataString(v ?? "");
        return g.Url
            .Replace("{key}", E(g.Key)).Replace("{header}", E(g.Header)).Replace("{entity}", E(g.EntityId))
            .Replace("{template}", E(m.DltTemplateId)).Replace("{mobile91}", E("91" + m.Mobile)).Replace("{mobile}", E(m.Mobile))
            .Replace("{unicode}", m.Text.Any(c => c > 127) ? "1" : "0").Replace("{text}", E(m.Text));
    }

    public async Task<(bool Ok, string Reply)> SendAsync(SmsService.GatewayConfig gateway, SmsOutgoing message, CancellationToken ct)
    {
        try
        {
            using var client = http.CreateClient("sms");
            client.Timeout = TimeSpan.FromSeconds(20);
            using var res = await client.GetAsync(BuildUrl(gateway, message), ct);
            var body = (await res.Content.ReadAsStringAsync(ct)).Trim();
            var ok = res.IsSuccessStatusCode && !body.Contains("error", StringComparison.OrdinalIgnoreCase);
            return (ok, $"{(int)res.StatusCode} {body}");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return (false, ex.Message);
        }
    }
}

/// <summary>For each sangha: make messages from new vouchers, make the day's reminders, send what is queued.</summary>
public sealed class SmsRunner(Db db, ISmsGateway gateway, ILogger<SmsRunner> log)
{
    // One run at a time, so the timer and a "send now" never hand the same message over twice
    private static readonly SemaphoreSlim Gate = new(1, 1);

    public async Task<SmsRunResult> RunAsync(string sanghaCode, bool forceReminders, CancellationToken ct)
    {
        await Gate.WaitAsync(ct);
        try { return await RunOnceAsync(sanghaCode, forceReminders, ct); }
        finally { Gate.Release(); }
    }

    private async Task<SmsRunResult> RunOnceAsync(string sanghaCode, bool forceReminders, CancellationToken ct)
    {
        await using var conn = await db.OpenTenantAsync(sanghaCode, ct);
        var now = DateTimeOffset.UtcNow;
        var made = await SmsService.ComposeAsync(conn, now);
        var reminders = await SmsService.RemindAsync(conn, now, forceReminders);
        int sent = 0, failed = 0;
        var (g, batch) = await SmsService.TakeBatchAsync(conn);
        if (g is not null)
            foreach (var m in batch)
            {
                var (ok, reply) = await gateway.SendAsync(g, m, ct);
                if (ok) { await SmsService.MarkSentAsync(conn, m.Id, reply); sent++; continue; }
                await SmsService.MarkFailedAsync(conn, m.Id, m.Attempts, reply);
                failed++;
                // Never the address (it holds the key) or the text; the mobile only by its last four digits
                var mobile = Mask(m.Mobile);
                var answer = reply.Length > 300 ? reply[..300] : reply;
                if (m.Attempts + 1 >= 3)
                    log.LogError("SMS {SmsId} for {Sangha} to {Mobile} (DLT template {Template}) failed 3 times, giving up: {Reply}",
                        m.Id, sanghaCode, mobile, m.DltTemplateId, answer);
                else
                    log.LogWarning("SMS {SmsId} for {Sangha} to {Mobile} (DLT template {Template}) not accepted, attempt {Attempt} of 3, will retry: {Reply}",
                        m.Id, sanghaCode, mobile, m.DltTemplateId, m.Attempts + 1, answer);
            }
        if (sent + failed > 0)
            log.LogInformation("SMS for {Sangha}: {Sent} sent, {Failed} not accepted; {Made} new messages, {Reminders} reminders",
                sanghaCode, sent, failed, made, reminders);
        return new SmsRunResult(made, reminders, sent, failed);
    }

    private static string Mask(string mobile) => mobile.Length > 4 ? new string('x', mobile.Length - 4) + mobile[^4..] : mobile;

    public async Task RunAllAsync(CancellationToken ct)
    {
        await using var catalog = await db.Catalog.OpenConnectionAsync(ct);
        var codes = (await catalog.QueryAsync<string>("SELECT code FROM sangha WHERE status <> 'SUSPENDED' ORDER BY code")).ToList();
        foreach (var code in codes)
        {
            try { await RunAsync(code, false, ct); }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex) { log.LogError(ex, "SMS outbox for {Sangha} could not run", code); }
        }
    }
}

public sealed class SmsDispatcher(SmsRunner runner, SmsOptions options, ILogger<SmsDispatcher> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        if (!options.Enabled) { log.LogInformation("SMS outbox is switched off (Sms:Enabled)"); return; }
        while (!stop.IsCancellationRequested)
        {
            try { await Task.Delay(TimeSpan.FromSeconds(Math.Max(5, options.EverySeconds)), stop); } catch (OperationCanceledException) { return; }
            try { await runner.RunAllAsync(stop); }
            catch (OperationCanceledException) { return; }
            catch (Exception ex) { log.LogError(ex, "SMS outbox could not run"); }
        }
    }
}

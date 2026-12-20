using Dapper;
using Sangha.Core.Bank;
using Sangha.Core.Data;

namespace Sangha.Api.Bank;

public sealed class BankOptions
{
    /// <summary>Checks payments with the bank in the background. Tests switch it off and use "Check with the bank".</summary>
    public bool Enabled { get; set; } = true;
    public int EverySeconds { get; set; } = 10;
}

/// <summary>Simulation answers as the bank would; live goes to the bank's own connector (ready once the bank shares its specifications).</summary>
public sealed class RoutingBankGateway(SimulatedBankGateway simulated, LiveBankGateway live) : IBankGateway
{
    private IBankGateway For(BankConnection c) => c.Mode == "LIVE" ? live : simulated;
    public Task<AccountCheck> VerifyAccountAsync(BankConnection c, string accountNo, string ifsc, string holderName, CancellationToken ct) =>
        For(c).VerifyAccountAsync(c, accountNo, ifsc, holderName, ct);
    public Task<SendResult> SendAsync(BankConnection c, PaymentOrder order, CancellationToken ct) => For(c).SendAsync(c, order, ct);
    public Task<PaymentStatus> StatusAsync(BankConnection c, string bankRef, string toAccount, DateTimeOffset sentAt, CancellationToken ct) =>
        For(c).StatusAsync(c, bankRef, toAccount, sentAt, ct);
}

/// <summary>For each sangha with the bank connection on: finish payments the bank has settled, put back failed ones, post money that waited for the day to open.</summary>
public sealed class BankRunner(Db db, IBankGateway gateway, ILogger<BankRunner> log)
{
    private static readonly SemaphoreSlim Gate = new(1, 1);

    public async Task<(int Paid, int Failed, int Posted)> RunAsync(string sanghaCode, CancellationToken ct)
    {
        await Gate.WaitAsync(ct);
        try
        {
            await using var conn = await db.OpenTenantAsync(sanghaCode, ct);
            var r = await BankService.RefreshAsync(conn, gateway, ct);
            if (r.Paid + r.Failed + r.Posted > 0)
                log.LogInformation("Bank for {Sangha}: {Paid} payments paid, {Failed} failed or returned (money put back), {Posted} credits posted",
                    sanghaCode, r.Paid, r.Failed, r.Posted);
            if (r.Failed > 0)
                log.LogWarning("Bank for {Sangha}: {Failed} payments failed or were returned; the money is back in savings", sanghaCode, r.Failed);
            return r;
        }
        finally { Gate.Release(); }
    }

    public async Task RunAllAsync(CancellationToken ct)
    {
        await using var catalog = await db.Catalog.OpenConnectionAsync(ct);
        var codes = (await catalog.QueryAsync<string>("SELECT code FROM sangha WHERE status <> 'SUSPENDED' ORDER BY code")).ToList();
        foreach (var code in codes)
        {
            try { await RunAsync(code, ct); }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex) { log.LogError(ex, "Bank check for {Sangha} could not run", code); }
        }
    }
}

public sealed class BankDispatcher(BankRunner runner, BankOptions options, ILogger<BankDispatcher> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        if (!options.Enabled) { log.LogInformation("Bank checks are switched off (Bank:Enabled)"); return; }
        while (!stop.IsCancellationRequested)
        {
            try { await Task.Delay(TimeSpan.FromSeconds(Math.Max(5, options.EverySeconds)), stop); } catch (OperationCanceledException) { return; }
            try { await runner.RunAllAsync(stop); }
            catch (OperationCanceledException) { return; }
            catch (Exception ex) { log.LogError(ex, "Bank checks could not run"); }
        }
    }
}

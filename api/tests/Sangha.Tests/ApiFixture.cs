using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Npgsql;

namespace Sangha.Tests;

/// <summary>
/// Starts the real API against a throwaway PostgreSQL catalog and demo sangha.
/// Set SANGHA_TEST_PG to point at a server (defaults to the local docker compose one).
/// Each fixture uses its own databases, so test classes never see each other's data.
/// </summary>
public abstract class ApiFixture : WebApplicationFactory<Program>, IAsyncLifetime
{
    public const string Password = "Test@12345";
    protected abstract string Code { get; }

    private static string Server =>
        Environment.GetEnvironmentVariable("SANGHA_TEST_PG")
        ?? "Host=localhost;Port=5432;Username=sangha;Password=sangha_local_dev";

    private string CatalogDb => "test_catalog_" + Code.Replace('-', '_');
    private string TenantDb => "sangha_" + Code.Replace('-', '_');

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.UseSetting("Database:Catalog", new NpgsqlConnectionStringBuilder(Server) { Database = CatalogDb }.ConnectionString);
        builder.UseSetting("Demo:AutoSeed", "true");
        builder.UseSetting("Demo:Code", Code);
        builder.UseSetting("Demo:Password", Password);
        builder.UseSetting("Auth:LoginsPerMinute", "10000");
        // Tests take backups only when they ask for one
        builder.UseSetting("Backup:Enabled", "false");
        builder.UseSetting("Backup:Folder", Path.Combine(Path.GetTempPath(), "sangha-test-backups", Code));
        builder.UseSetting("Backup:Key", "test passphrase for backups");
        builder.UseSetting("Bank:Enabled", "false");
        builder.UseSetting("Logging:File:Path", Path.Combine(Path.GetTempPath(), "sangha-test-logs", Code));
    }

    public async Task InitializeAsync()
    {
        NpgsqlConnection.ClearAllPools();
        await using var conn = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(Server) { Database = "postgres" }.ConnectionString);
        await conn.OpenAsync();
        foreach (var db in new[] { CatalogDb, TenantDb })
        {
            await using var cmd = new NpgsqlCommand($"DROP DATABASE IF EXISTS \"{db}\" WITH (FORCE)", conn);
            await cmd.ExecuteNonQueryAsync();
        }
        _ = Server; // touch so failures surface here
        CreateClient(); // starts the host, which builds and seeds the databases
    }

    Task IAsyncLifetime.DisposeAsync() => Task.CompletedTask;

    /// <summary>Every drawer counted exactly and taken into the safe, as at day-end.</summary>
    public async Task HandOverAllCashAsync()
    {
        foreach (var user in new[] { "cashier1", "clerk1", "manager1" })
        {
            var c = await LoginAsync(user);
            var pos = await (await c.GetAsync("/api/cash/position")).BodyAsync();
            var mine = pos.GetProperty("myDrawer");
            if (mine.ValueKind != JsonValueKind.String) continue;
            var drawer = pos.GetProperty("drawers").EnumerateArray().First(d => d.GetProperty("accountNo").GetString() == mine.GetString());
            var balance = decimal.Parse(drawer.GetProperty("balance").ToString(), System.Globalization.CultureInfo.InvariantCulture);
            if (balance == 0) continue;
            var fives = (int)Math.Floor(balance / 500);
            var ones = (int)Math.Floor(balance - fives * 500);
            var loose = balance - fives * 500 - ones;
            var res = await c.PostAsJsonAsync("/api/cash/handovers", new { denominations = new Dictionary<string, int> { ["N500"] = fives, ["C1"] = ones }, looseAmount = loose, remarks = (string?)null });
            res.EnsureSuccessStatusCode();
        }
        var manager = await LoginAsync("manager1");
        var all = await (await manager.GetAsync("/api/cash/position")).BodyAsync();
        foreach (var d in all.GetProperty("drawers").EnumerateArray())
            if (d.GetProperty("waiting").ValueKind == JsonValueKind.Object)
                (await manager.PostAsJsonAsync($"/api/cash/handovers/{d.GetProperty("waiting").GetProperty("id").GetInt64()}/accept", new { note = (string?)null })).EnsureSuccessStatusCode();
    }

    public async Task<HttpClient> LoginAsync(string username, short branchId = 1)
    {
        var client = CreateClient();
        var res = await client.PostAsJsonAsync("/api/auth/login", new { sangha = Code, username, password = Password });
        res.EnsureSuccessStatusCode();
        var body = await res.Content.ReadFromJsonAsync<JsonElement>();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", body.GetProperty("token").GetString());
        client.DefaultRequestHeaders.Add("X-Branch-Id", branchId.ToString());
        return client;
    }

    public string SanghaCode => Code;
}

public sealed class CounterFixture : ApiFixture
{
    protected override string Code => "test-counter";
}

public sealed class DayFixture : ApiFixture
{
    protected override string Code => "test-day";
}

public static class Json
{
    public static async Task<JsonElement> BodyAsync(this HttpResponseMessage res) =>
        await res.Content.ReadFromJsonAsync<JsonElement>();

    /// <summary>The error code of a refused request.</summary>
    public static async Task<string?> CodeAsync(this HttpResponseMessage res) =>
        (await res.BodyAsync()).GetProperty("code").GetString();

    public static decimal Money(this JsonElement e, string property) =>
        decimal.Parse(e.GetProperty(property).GetString()!, System.Globalization.CultureInfo.InvariantCulture);

    public static string Key() => "t-" + Guid.NewGuid().ToString("N");
}

public sealed class AdmissionFixture : ApiFixture
{
    protected override string Code => "test-admission";
}

public sealed class MemberRecordFixture : ApiFixture
{
    protected override string Code => "test-member-record";
}

public sealed class MemberEditFixture : ApiFixture
{
    protected override string Code => "test-member-edit";
}

public sealed class ReceiptFixture : ApiFixture
{
    protected override string Code => "test-receipt";
}

public sealed class MemberListFixture : ApiFixture
{
    protected override string Code => "test-member-list";
}

public sealed class ClosureFixture : ApiFixture
{
    protected override string Code => "test-closure";
}

public sealed class DashboardFixture : ApiFixture
{
    protected override string Code => "test-dashboard";
}

public sealed class AuditFixture : ApiFixture
{
    protected override string Code => "test-audit";
}

public sealed class UsersFixture : ApiFixture
{
    protected override string Code => "test-users";
}

public sealed class VouchersFixture : ApiFixture
{
    protected override string Code => "test-vouchers";
}

public sealed class ProfileFixture : ApiFixture
{
    protected override string Code => "test-profile";
}

public sealed class OpeningFixture : ApiFixture
{
    protected override string Code => "test-opening";
}

public sealed class FdFixture : ApiFixture
{
    protected override string Code => "test-fd";
}

public sealed class GoldFixture : ApiFixture
{
    protected override string Code => "test-gold";
}

public sealed class GoldPhotoFixture : ApiFixture
{
    protected override string Code => "test-gold-photo";
}

public sealed class CashFixture : ApiFixture
{
    protected override string Code => "test-cash";
}

public sealed class SavingsInterestFixture : ApiFixture
{
    protected override string Code => "test-sbint";
}

public sealed class RdFixture : ApiFixture
{
    protected override string Code => "test-rd";
}

public sealed class DepositLoanFixture : ApiFixture
{
    protected override string Code => "test-dl";
}

public sealed class TermLoanFixture : ApiFixture
{
    protected override string Code => "test-loans";
}

public sealed class ReportFixture : ApiFixture
{
    protected override string Code => "test-reports";
}

public sealed class BackupFixture : ApiFixture
{
    protected override string Code => "test-backup";
}

public sealed class PigmyFixture : ApiFixture
{
    protected override string Code => "test-pigmy";
}

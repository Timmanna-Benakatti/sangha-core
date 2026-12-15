using Dapper;
using Npgsql;
using Sangha.Api.Infrastructure;
using Sangha.Core.Data;
using Sangha.Core.Platform;

namespace Sangha.Api;

/// <summary>Database setup commands, also used on start-up in development.</summary>
public static class Setup
{
    public static async Task RunCommandAsync(WebApplication app, string command)
    {
        var log = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("Setup");
        var db = app.Services.GetRequiredService<Db>();
        var options = app.Services.GetRequiredService<DbOptions>();
        var scripts = Path.Combine(AppContext.BaseDirectory, "db");
        var migrator = new Migrator(db, scripts, m => log.LogInformation("{Message}", m));

        await EnsureCatalogDatabaseAsync(options.Catalog, log);

        if (command == "migrate")
        {
            await migrator.MigrateAllAsync();
            return;
        }

        // demo: catalog + the demo sangha with sample data and demo passwords
        var code = app.Configuration["Demo:Code"] ?? "sadguru-sai";
        var database = "sangha_" + code.Replace('-', '_');
        await migrator.MigrateAllAsync();
        await migrator.CreateSanghaAsync(code,
            "Shri Sadguru Sai Pattina Sahakari Sangha Niyamita, Kaladagi",
            "ಶ್ರೀ ಸದ್ಗುರು ಸಾಯಿ ಪತ್ತಿನ ಸಹಕಾರಿ ಸಂಘ ನಿಯಮಿತ, ಕಲಾದಗಿ", "KCS_1959");

        await using var conn = await db.OpenTenantAsync(code);
        var seeded = await conn.ExecuteScalarAsync<bool>("SELECT EXISTS (SELECT 1 FROM branch)");
        if (!seeded)
        {
            await migrator.RunScriptAsync(database, Path.Combine(scripts, "seed", "demo_tenant.sql"));
            log.LogInformation("Loaded demo data");
        }

        var password = app.Configuration["Demo:Password"];
        if (!string.IsNullOrWhiteSpace(password))
        {
            foreach (var (id, username) in await IdentityStore.UsersWithoutPasswordAsync(conn))
            {
                await IdentityStore.SetPasswordHashAsync(conn, id, Passwords.Hash(password));
                log.LogInformation("Set demo password for {User}", username);
            }
        }
    }

    private static async Task EnsureCatalogDatabaseAsync(string catalogConnectionString, ILogger log)
    {
        var builder = new NpgsqlConnectionStringBuilder(catalogConnectionString);
        var name = builder.Database!;
        builder.Database = "postgres";
        await using var conn = new NpgsqlConnection(builder.ConnectionString);
        // The database may still be starting (first Docker run, PC just booted): wait up to a minute.
        for (var attempt = 1; ; attempt++)
        {
            try { await conn.OpenAsync(); break; }
            catch (Exception ex) when (attempt >= 30 && ex is NpgsqlException or System.Net.Sockets.SocketException)
            {
                throw new InvalidOperationException(
                    $"Cannot reach the database at {builder.Host}:{builder.Port} after one minute. " +
                    "Check that PostgreSQL (or Docker Desktop) is running and that Database:Catalog in appsettings is right.", ex);
            }
            catch (Exception ex) when (ex is NpgsqlException or System.Net.Sockets.SocketException)
            {
                log.LogWarning("Database not ready yet ({Message}); retrying in 2 seconds", ex.Message);
                await Task.Delay(TimeSpan.FromSeconds(2));
            }
        }
        var exists = await conn.ExecuteScalarAsync<bool>("SELECT EXISTS (SELECT 1 FROM pg_database WHERE datname = @name)", new { name });
        if (!exists)
        {
            await conn.ExecuteAsync($"CREATE DATABASE \"{name}\"");
            log.LogInformation("Created catalog database {Name}", name);
        }
    }
}

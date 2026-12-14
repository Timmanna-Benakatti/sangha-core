using System.Security.Cryptography;
using System.Text;
using Dapper;
using Npgsql;

namespace Sangha.Core.Data;

/// <summary>
/// Applies the numbered SQL scripts in db/catalog and db/tenant, once each, in name order.
/// Every database records what it has run in schema_migrations, so the same command
/// upgrades a fresh install, an existing sangha, or every sangha on a SaaS server.
/// </summary>
public sealed class Migrator(Db db, string scriptsRoot, Action<string> log)
{
    public async Task MigrateAllAsync(CancellationToken ct = default)
    {
        await using (var conn = await db.Catalog.OpenConnectionAsync(ct))
        {
            await ApplyFolderAsync(conn, Path.Combine(scriptsRoot, "catalog"), ct);
        }

        await using var catalog = await db.Catalog.OpenConnectionAsync(ct);
        var sanghas = (await catalog.QueryAsync<(string Code, string DatabaseName)>(
            "SELECT code, database_name FROM sangha WHERE status <> 'SUSPENDED' ORDER BY id")).ToList();
        foreach (var (code, databaseName) in sanghas)
        {
            await using var conn = await db.TenantSource(databaseName).OpenConnectionAsync(ct);
            log($"Sangha {code}:");
            var applied = await ApplyFolderAsync(conn, Path.Combine(scriptsRoot, "tenant"), ct);
            await catalog.ExecuteAsync("UPDATE sangha SET schema_version = @applied WHERE code = @code", new { applied, code });
        }
    }

    /// <summary>Creates a sangha's database if it is missing, registers it in the catalog and migrates it.</summary>
    public async Task CreateSanghaAsync(string code, string nameEn, string nameKn, string act, CancellationToken ct = default)
    {
        var databaseName = "sangha_" + code.Replace('-', '_');
        await using (var conn = await db.Catalog.OpenConnectionAsync(ct))
        {
            var exists = await conn.ExecuteScalarAsync<bool>("SELECT EXISTS (SELECT 1 FROM pg_database WHERE datname = @databaseName)", new { databaseName });
            if (!exists)
            {
                await conn.ExecuteAsync($"CREATE DATABASE \"{databaseName}\"");
                log($"Created database {databaseName}");
            }
            await conn.ExecuteAsync(
                """
                INSERT INTO sangha (code, name_en, name_kn, registered_act, database_name)
                VALUES (@code, @nameEn, @nameKn, @act, @databaseName)
                ON CONFLICT (code) DO NOTHING
                """, new { code, nameEn, nameKn, act, databaseName });
        }
        await using var tenant = await db.TenantSource(databaseName).OpenConnectionAsync(ct);
        await ApplyFolderAsync(tenant, Path.Combine(scriptsRoot, "tenant"), ct);
    }

    public async Task RunScriptAsync(string databaseName, string path, CancellationToken ct = default)
    {
        await using var conn = await db.TenantSource(databaseName).OpenConnectionAsync(ct);
        await using var cmd = new NpgsqlCommand(await File.ReadAllTextAsync(path, ct), conn);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private async Task<int> ApplyFolderAsync(NpgsqlConnection conn, string folder, CancellationToken ct)
    {
        await conn.ExecuteAsync(
            """
            CREATE TABLE IF NOT EXISTS schema_migrations (
                script      varchar(200) PRIMARY KEY,
                checksum    char(64)     NOT NULL,
                applied_at  timestamptz  NOT NULL DEFAULT now()
            )
            """);
        var done = (await conn.QueryAsync<(string Script, string Checksum)>("SELECT script, checksum FROM schema_migrations"))
            .ToDictionary(x => x.Script, x => x.Checksum);

        var scripts = Directory.GetFiles(folder, "*.sql").OrderBy(f => Path.GetFileName(f), StringComparer.Ordinal).ToList();
        foreach (var file in scripts)
        {
            var name = Path.GetFileName(file);
            var sql = await File.ReadAllTextAsync(file, ct);
            var checksum = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sql.ReplaceLineEndings("\n")))).ToLowerInvariant();
            if (done.TryGetValue(name, out var previous))
            {
                if (previous != checksum)
                    throw new InvalidOperationException($"{name} was changed after it was applied. Add a new script instead of editing an applied one.");
                continue;
            }
            // Scripts carry their own BEGIN/COMMIT; the bookkeeping row is written right after
            await using (var cmd = new NpgsqlCommand(sql, conn) { CommandTimeout = 600 })
            {
                await cmd.ExecuteNonQueryAsync(ct);
            }
            await conn.ExecuteAsync("INSERT INTO schema_migrations (script, checksum) VALUES (@name, @checksum)", new { name, checksum });
            log($"  applied {name}");
        }
        return scripts.Count;
    }
}

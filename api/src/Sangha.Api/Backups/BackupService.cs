using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using Dapper;
using Npgsql;
using Sangha.Core.Data;
using Sangha.Core.Platform;

namespace Sangha.Api.Backups;

public sealed class BackupOptions
{
    /// <summary>Folder for backup files; relative paths are under the app folder. In Docker, mount a volume here.</summary>
    public string Folder { get; set; } = "backups";
    /// <summary>Passphrase that encrypts every file. Without it files are written plain and the screen warns.</summary>
    public string? Key { get; set; }
    public bool Enabled { get; set; } = true;
    /// <summary>Local time (India) of the nightly run, HH:mm.</summary>
    public string Time { get; set; } = "22:30";
    public int KeepDays { get; set; } = 14;
    public int KeepWeeks { get; set; } = 8;
    public int KeepMonths { get; set; } = 12;
    /// <summary>Folder holding pg_dump and pg_restore, if they are not on the PATH.</summary>
    public string? ToolsFolder { get; set; }
}

public sealed record BackupRun(long Id, string DatabaseName, string? SanghaCode, string Kind, string Status, DateTime StartedAt,
    DateTime? FinishedAt, string? FileName, long? SizeBytes, string? Sha256, bool Encrypted, string? RequestedBy, string? Error, DateTime? PrunedAt);

/// <summary>
/// Copies each sangha's database (and the catalog) with pg_dump into the backup folder, encrypts it, checks the copy
/// can be read back, records the run, and deletes copies the keep rules no longer need.
/// </summary>
public sealed class BackupService(Db db, DbOptions dbOptions, BackupOptions options, IHostEnvironment env, ILogger<BackupService> log)
{
    private static readonly SemaphoreSlim Gate = new(1, 1);
    public static readonly TimeZoneInfo India = TimeZoneInfo.FindSystemTimeZoneById("Asia/Kolkata");
    private const string Stamp = "yyyyMMdd-HHmmss";

    public string FolderPath => Path.IsPathRooted(options.Folder) ? options.Folder : Path.Combine(env.ContentRootPath, options.Folder);
    public bool Encrypting => !string.IsNullOrWhiteSpace(options.Key);
    public BackupOptions Options => options;

    /// <summary>Backs up the catalog and every active sangha, one after another. Returns the runs.</summary>
    public async Task<IReadOnlyList<BackupRun>> RunAllAsync(string kind, string? requestedBy, CancellationToken ct = default)
    {
        await using var catalog = await db.Catalog.OpenConnectionAsync(ct);
        var sanghas = (await catalog.QueryAsync<(string Code, string DatabaseName)>(
            "SELECT code, database_name FROM sangha WHERE status <> 'SUSPENDED' ORDER BY code")).ToList();
        var catalogName = new NpgsqlConnectionStringBuilder(dbOptions.Catalog).Database!;
        var runs = new List<BackupRun> { await RunOneAsync(catalogName, null, kind, requestedBy, ct) };
        foreach (var (code, name) in sanghas) runs.Add(await RunOneAsync(name, code, kind, requestedBy, ct));
        return runs;
    }

    /// <summary>Backs up one database. Never throws for a failed copy: the failure is recorded on the run.</summary>
    public async Task<BackupRun> RunOneAsync(string databaseName, string? sanghaCode, string kind, string? requestedBy, CancellationToken ct = default)
    {
        await Gate.WaitAsync(ct);
        try
        {
            await using var catalog = await db.Catalog.OpenConnectionAsync(ct);
            var id = await catalog.ExecuteScalarAsync<long>(
                "INSERT INTO backup_run (database_name, sangha_code, kind, encrypted, requested_by) VALUES (@databaseName, @sanghaCode, @kind, @enc, @requestedBy) RETURNING id",
                new { databaseName, sanghaCode, kind, enc = Encrypting, requestedBy });

            var folder = sanghaCode ?? "_catalog";
            var local = TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, India);
            var file = $"{folder}/{folder}_{local.ToString(Stamp, CultureInfo.InvariantCulture)}.dump{(Encrypting ? BackupCrypto.Extension : "")}";
            var full = Path.Combine(FolderPath, file);
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            var temp = full + ".part";
            var plain = Path.Combine(Path.GetTempPath(), $"sangha-{Guid.NewGuid():N}.dump");
            try
            {
                var cs = new NpgsqlConnectionStringBuilder(databaseName == new NpgsqlConnectionStringBuilder(dbOptions.Catalog).Database
                    ? dbOptions.Catalog : db.TenantConnectionString(databaseName));
                await RunToolAsync("pg_dump", ["-Fc", "-Z", "6", "--no-owner", "--no-privileges", "-h", cs.Host!, "-p", cs.Port.ToString(CultureInfo.InvariantCulture),
                    "-U", cs.Username!, "-d", databaseName, "-f", plain], cs.Password, ct);
                // The copy must read back before it counts
                await RunToolAsync("pg_restore", ["--list", plain], null, ct);

                if (Encrypting)
                {
                    await using (var input = File.OpenRead(plain))
                    await using (var output = File.Create(temp))
                        await BackupCrypto.EncryptAsync(input, output, options.Key!, ct);
                }
                else File.Copy(plain, temp, overwrite: true);
                File.Move(temp, full, overwrite: true);

                string sha;
                await using (var s = File.OpenRead(full)) sha = Convert.ToHexStringLower(await SHA256.HashDataAsync(s, ct));
                var size = new FileInfo(full).Length;
                await catalog.ExecuteAsync(
                    "UPDATE backup_run SET status = 'OK', finished_at = now(), file_name = @file, size_bytes = @size, sha256 = @sha WHERE id = @id",
                    new { id, file, size, sha });
                log.LogInformation("Backed up {Database} to {File} ({Size} bytes)", databaseName, file, size);
                await PruneAsync(catalog, folder, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log.LogError(ex, "Backup of {Database} failed", databaseName);
                await catalog.ExecuteAsync("UPDATE backup_run SET status = 'FAILED', finished_at = now(), error = @error WHERE id = @id",
                    new { id, error = ex.Message.Length > 2000 ? ex.Message[..2000] : ex.Message });
                TryDelete(temp);
            }
            finally { TryDelete(plain); }
            return await catalog.QuerySingleAsync<BackupRun>(RunSelect + " WHERE id = @id", new { id });
        }
        finally { Gate.Release(); }
    }

    public const string RunSelect =
        """
        SELECT id AS "Id", database_name AS "DatabaseName", sangha_code AS "SanghaCode", kind AS "Kind", status AS "Status",
               started_at AS "StartedAt", finished_at AS "FinishedAt", file_name AS "FileName", size_bytes AS "SizeBytes",
               sha256 AS "Sha256", encrypted AS "Encrypted", requested_by AS "RequestedBy", error AS "Error", pruned_at AS "PrunedAt"
          FROM backup_run
        """;

    /// <summary>Deletes the files of one folder that the keep rules no longer need.</summary>
    private async Task PruneAsync(NpgsqlConnection catalog, string folder, CancellationToken ct)
    {
        var dir = Path.Combine(FolderPath, folder);
        var files = Directory.GetFiles(dir, $"{folder}_*.dump*").Where(f => !f.EndsWith(".part"))
            .Select(f => (Path: f, At: StampOf(f))).Where(f => f.At is not null).ToList();
        var now = TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, India);
        var drop = BackupRetention.ToDelete(files.Select(f => f.At!.Value), now, options.KeepDays, options.KeepWeeks, options.KeepMonths).ToHashSet();
        foreach (var f in files.Where(f => drop.Contains(f.At!.Value)))
        {
            TryDelete(f.Path);
            var rel = $"{folder}/{System.IO.Path.GetFileName(f.Path)}";
            await catalog.ExecuteAsync("UPDATE backup_run SET pruned_at = now() WHERE file_name = @rel AND pruned_at IS NULL", new { rel });
            log.LogInformation("Removed old backup {File}", rel);
        }
    }

    private static DateTime? StampOf(string path)
    {
        var name = Path.GetFileName(path);
        var at = name.IndexOf('_');
        var dot = name.IndexOf(".dump", StringComparison.Ordinal);
        return at > 0 && dot > at && DateTime.TryParseExact(name[(at + 1)..dot], Stamp, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;
    }

    /// <summary>Restores a backup file into a new, empty database. Never touches an existing database.</summary>
    public async Task RestoreAsync(string file, string newDatabase, CancellationToken ct = default)
    {
        if (!System.Text.RegularExpressions.Regex.IsMatch(newDatabase, "^[a-z0-9_]{3,63}$"))
            throw new ArgumentException("Database names use small letters, digits and _ only.");
        await using (var conn = await db.Catalog.OpenConnectionAsync(ct))
        {
            if (await conn.ExecuteScalarAsync<bool>("SELECT EXISTS (SELECT 1 FROM pg_database WHERE datname = @newDatabase)", new { newDatabase }))
                throw new InvalidOperationException($"Database {newDatabase} already exists. Restore into a new name, then switch over.");
            await conn.ExecuteAsync($"CREATE DATABASE \"{newDatabase}\"");
        }
        var plain = file;
        var temp = (string?)null;
        try
        {
            if (file.EndsWith(BackupCrypto.Extension, StringComparison.Ordinal))
            {
                if (!Encrypting) throw new InvalidOperationException("This file is encrypted; set Backup:Key to the passphrase it was made with.");
                temp = Path.Combine(Path.GetTempPath(), $"sangha-{Guid.NewGuid():N}.dump");
                await using (var input = File.OpenRead(file))
                await using (var output = File.Create(temp))
                    await BackupCrypto.DecryptAsync(input, output, options.Key!, ct);
                plain = temp;
            }
            var cs = new NpgsqlConnectionStringBuilder(db.TenantConnectionString(newDatabase));
            await RunToolAsync("pg_restore", ["--no-owner", "--no-privileges", "--exit-on-error", "-h", cs.Host!, "-p", cs.Port.ToString(CultureInfo.InvariantCulture),
                "-U", cs.Username!, "-d", newDatabase, plain], cs.Password, ct);
        }
        finally { if (temp is not null) TryDelete(temp); }
    }

    private string? _toolsFolder;

    /// <summary>
    /// The folder of pg_dump and pg_restore matching the server's major version: newer tools can write settings an
    /// older server does not know (pg_restore 17 sends transaction_timeout, which 16 refuses). Uses Backup:ToolsFolder
    /// when set, else the usual install folders on Linux and Windows, else whatever is on the PATH.
    /// </summary>
    private async Task<string?> ToolsFolderAsync(CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(options.ToolsFolder)) return options.ToolsFolder;
        if (_toolsFolder is not null) return _toolsFolder.Length == 0 ? null : _toolsFolder;
        await using var conn = await db.Catalog.OpenConnectionAsync(ct);
        var major = (await conn.ExecuteScalarAsync<int>("SELECT current_setting('server_version_num')::int")) / 10000;
        var candidates = new[]
        {
            $"/usr/lib/postgresql/{major}/bin",
            $"/usr/pgsql-{major}/bin",
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "PostgreSQL", major.ToString(CultureInfo.InvariantCulture), "bin"),
        };
        _toolsFolder = candidates.FirstOrDefault(d => File.Exists(Path.Combine(d, "pg_restore")) || File.Exists(Path.Combine(d, "pg_restore.exe"))) ?? "";
        if (_toolsFolder.Length == 0) log.LogWarning("No PostgreSQL {Major} tools found; using pg_dump and pg_restore from the PATH", major);
        return _toolsFolder.Length == 0 ? null : _toolsFolder;
    }

    private async Task RunToolAsync(string tool, string[] args, string? password, CancellationToken ct)
    {
        var folder = await ToolsFolderAsync(ct);
        var exe = folder is null ? tool : Path.Combine(folder, OperatingSystem.IsWindows() ? tool + ".exe" : tool);
        var psi = new ProcessStartInfo(exe) { RedirectStandardError = true, RedirectStandardOutput = true, UseShellExecute = false };
        foreach (var a in args) psi.ArgumentList.Add(a);
        if (password is not null) psi.Environment["PGPASSWORD"] = password;
        using var p = Process.Start(psi) ?? throw new InvalidOperationException($"Could not start {tool}");
        var stderr = p.StandardError.ReadToEndAsync(ct);
        _ = p.StandardOutput.ReadToEndAsync(ct);
        await p.WaitForExitAsync(ct);
        if (p.ExitCode != 0) throw new InvalidOperationException($"{tool} failed: {(await stderr).Trim()}");
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch (IOException) { }
    }
}

/// <summary>Runs the backup every night at the set time, and once soon after start-up if last night's was missed.</summary>
public sealed class BackupScheduler(BackupService backups, Db db, ILogger<BackupScheduler> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        if (!backups.Options.Enabled) { log.LogWarning("Nightly backups are switched off (Backup:Enabled)"); return; }
        if (!backups.Encrypting) log.LogWarning("Backup:Key is not set: backups are written without encryption");
        try
        {
            await Task.Delay(TimeSpan.FromMinutes(2), stop);
            await using var conn = await db.Catalog.OpenConnectionAsync(stop);
            var last = await conn.ExecuteScalarAsync<DateTime?>("SELECT max(finished_at) FROM backup_run WHERE status = 'OK' AND kind <> 'MANUAL'");
            if (last is null || DateTime.UtcNow - last.Value > TimeSpan.FromHours(26)) await backups.RunAllAsync("CATCH_UP", null, stop);
        }
        catch (OperationCanceledException) { return; }
        catch (Exception ex) { log.LogError(ex, "Catch-up backup could not run"); }

        while (!stop.IsCancellationRequested)
        {
            var wait = UntilNext(backups.Options.Time, DateTime.UtcNow);
            try { await Task.Delay(wait, stop); } catch (OperationCanceledException) { return; }
            try { await backups.RunAllAsync("NIGHTLY", null, stop); }
            catch (OperationCanceledException) { return; }
            catch (Exception ex) { log.LogError(ex, "Nightly backup could not run"); }
        }
    }

    /// <summary>Time from now until the next HH:mm in India.</summary>
    public static TimeSpan UntilNext(string hhmm, DateTime utcNow)
    {
        var t = TimeOnly.TryParseExact(hhmm, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var x) ? x : new TimeOnly(22, 30);
        var local = TimeZoneInfo.ConvertTimeFromUtc(utcNow, BackupService.India);
        var next = local.Date + t.ToTimeSpan();
        if (next <= local) next = next.AddDays(1);
        return TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(next, DateTimeKind.Unspecified), BackupService.India) - utcNow;
    }
}

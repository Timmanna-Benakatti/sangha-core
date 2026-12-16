using Dapper;
using Sangha.Api.Infrastructure;
using Sangha.Core.Common;
using Sangha.Core.Data;
using Sangha.Core.Ledger;

namespace Sangha.Api.Backups;

public sealed record BackupStatus(bool Enabled, bool Encrypted, string Schedule, int KeepDays, int KeepWeeks, int KeepMonths,
    DateTime? LastOkAt, bool Stale, BackupRun? LastFailed, IReadOnlyList<BackupRun> Runs);

public static class BackupEndpoints
{
    /// <summary>Backups are seen and taken by the sangha's administrators only.</summary>
    private static void RequireAdmin(RequestContext ctx)
    {
        if (ctx.Role != "ADMIN") throw DomainException.Forbidden("Only an administrator can see or take backups");
    }

    public static void MapBackups(this RouteGroupBuilder secured)
    {
        secured.MapGet("/backups", async (ApiContext api, BackupService backups, Db db) =>
        {
            var (_, ctx) = await api.ForBranchAsync();
            RequireAdmin(ctx);
            var name = (await db.FindSanghaAsync(ctx.SanghaCode))!.DatabaseName;
            await using var catalog = await db.Catalog.OpenConnectionAsync();
            var runs = (await catalog.QueryAsync<BackupRun>(BackupService.RunSelect + " WHERE database_name = @name ORDER BY started_at DESC LIMIT 60", new { name })).ToList();
            var lastOk = runs.FirstOrDefault(r => r.Status == "OK")?.FinishedAt;
            var lastFailed = runs.FirstOrDefault()?.Status == "FAILED" ? runs.First() : null;
            var o = backups.Options;
            return Results.Ok(new BackupStatus(o.Enabled, backups.Encrypting, o.Time, o.KeepDays, o.KeepWeeks, o.KeepMonths, lastOk,
                lastOk is null || DateTime.UtcNow - lastOk.Value > TimeSpan.FromHours(26), lastFailed, runs));
        });

        secured.MapPost("/backups", async (ApiContext api, BackupService backups, Db db) =>
        {
            var (conn, ctx) = await api.ForBranchAsync();
            RequireAdmin(ctx);
            var name = (await db.FindSanghaAsync(ctx.SanghaCode))!.DatabaseName;
            var who = await conn.ExecuteScalarAsync<string>("SELECT full_name FROM app_user WHERE id = @id", new { id = ctx.UserId });
            var run = await backups.RunOneAsync(name, ctx.SanghaCode, "MANUAL", who);
            await Audit.WriteAsync(conn, null, ctx, "BACKUP_TAKEN", "backup", run.Id.ToString(), new { run.Status, run.FileName });
            return Results.Ok(run);
        });

        secured.MapGet("/backups/{id:long}/file", async (long id, ApiContext api, BackupService backups, Db db) =>
        {
            var (conn, ctx) = await api.ForBranchAsync();
            RequireAdmin(ctx);
            var name = (await db.FindSanghaAsync(ctx.SanghaCode))!.DatabaseName;
            await using var catalog = await db.Catalog.OpenConnectionAsync();
            var run = await catalog.QuerySingleOrDefaultAsync<BackupRun>(BackupService.RunSelect + " WHERE id = @id AND database_name = @name", new { id, name })
                ?? throw DomainException.NotFound("No such backup");
            var path = run.FileName is null ? null : Path.Combine(backups.FolderPath, run.FileName);
            if (run.Status != "OK" || run.PrunedAt is not null || path is null || !File.Exists(path))
                throw new DomainException("BACKUP_GONE", "This backup file is no longer kept");
            await Audit.WriteAsync(conn, null, ctx, "BACKUP_DOWNLOADED", "backup", id.ToString(), new { run.FileName });
            return Results.File(path, "application/octet-stream", Path.GetFileName(path));
        });
    }
}

public static class BackupCommands
{
    public static async Task<int> RunAsync(WebApplication app, string[] args)
    {
        var backups = app.Services.GetRequiredService<BackupService>();
        var log = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("Backup");
        if (args[0] == "backup")
        {
            var runs = await backups.RunAllAsync("MANUAL", "command line");
            foreach (var r in runs) log.LogInformation("{Database}: {Status} {File} {Error}", r.DatabaseName, r.Status, r.FileName, r.Error);
            return runs.All(r => r.Status == "OK") ? 0 : 1;
        }
        if (args.Length < 3) { log.LogError("Usage: restore <backup file> <new database name>"); return 2; }
        await backups.RestoreAsync(args[1], args[2]);
        log.LogInformation("Restored {File} into {Database}. To use it, point the sangha's database_name in the catalog at it.", args[1], args[2]);
        return 0;
    }
}

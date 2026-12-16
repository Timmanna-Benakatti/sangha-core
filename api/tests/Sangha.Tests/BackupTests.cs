using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using Dapper;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Sangha.Api.Backups;
using Sangha.Core.Data;
using Sangha.Core.Platform;

namespace Sangha.Tests;

public sealed class BackupCryptoTests
{
    private static async Task<byte[]> RoundTrip(byte[] data, string encryptKey, string decryptKey, Func<byte[], byte[]>? tamper = null)
    {
        using var enc = new MemoryStream();
        await BackupCrypto.EncryptAsync(new MemoryStream(data), enc, encryptKey);
        var sealedBytes = tamper is null ? enc.ToArray() : tamper(enc.ToArray());
        using var dec = new MemoryStream();
        await BackupCrypto.DecryptAsync(new MemoryStream(sealedBytes), dec, decryptKey);
        return dec.ToArray();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(100)]
    [InlineData(1 << 20)]                 // exactly one chunk
    [InlineData((3 << 20) + 12345)]       // several chunks
    public async Task Encrypted_backups_come_back_unchanged(int size)
    {
        var data = RandomNumberGenerator.GetBytes(size);
        Assert.Equal(data, await RoundTrip(data, "key", "key"));
    }

    [Fact]
    public async Task Wrong_key_cut_short_or_changed_files_are_refused()
    {
        var data = RandomNumberGenerator.GetBytes((2 << 20) + 10);
        await Assert.ThrowsAsync<CryptographicException>(() => RoundTrip(data, "key", "other"));
        // Dropping the last chunk leaves a file that still looks whole up to there: it must not pass
        await Assert.ThrowsAnyAsync<Exception>(() => RoundTrip(data, "key", "key", b => b[..(b.Length - (10 + 4 + 16))]));
        await Assert.ThrowsAnyAsync<Exception>(() => RoundTrip(data, "key", "key", b => { b[^20] ^= 1; return b; }));
        await Assert.ThrowsAsync<InvalidDataException>(() => RoundTrip(data, "key", "key", b => { b[0] = (byte)'X'; return b; }));
    }

    [Fact]
    public void Keep_rules_keep_recent_days_sundays_and_month_starts()
    {
        // One backup every night at 22:30 for 400 days up to 16-12-2026 (a Wednesday)
        var now = new DateTime(2026, 12, 16, 23, 0, 0);
        var all = Enumerable.Range(0, 400).Select(i => now.Date.AddDays(-i).AddHours(22.5)).ToList();
        var drop = BackupRetention.ToDelete(all, now, days: 14, weeks: 8, months: 12).ToHashSet();
        var kept = all.Where(f => !drop.Contains(f)).ToList();
        Assert.All(all.Take(14), f => Assert.Contains(f, kept));                                         // last 14 days
        var sundays = all.Where(f => f.DayOfWeek == DayOfWeek.Sunday).ToList();
        Assert.All(sundays.Take(8), f => Assert.Contains(f, kept));                                     // last 8 Sundays
        Assert.DoesNotContain(sundays[9], kept);                                                         // an older Sunday, not a month start
        Assert.Contains(new DateTime(2026, 1, 1, 22, 30, 0), kept);                                    // a month start
        Assert.DoesNotContain(new DateTime(2025, 12, 1, 22, 30, 0), kept);                              // 13th month back
        Assert.True(kept.Count <= 14 + 8 + 12);
    }

    [Fact]
    public void Nightly_run_is_at_the_set_time_in_India()
    {
        // 16:00 UTC is 21:30 in India: next 22:30 is an hour away
        Assert.Equal(TimeSpan.FromHours(1), BackupScheduler.UntilNext("22:30", new DateTime(2026, 12, 16, 16, 0, 0, DateTimeKind.Utc)));
        // 17:30 UTC is 23:00: the next run is tomorrow
        Assert.Equal(TimeSpan.FromHours(23.5), BackupScheduler.UntilNext("22:30", new DateTime(2026, 12, 16, 17, 30, 0, DateTimeKind.Utc)));
    }
}

public sealed class BackupTests(BackupFixture api) : IClassFixture<BackupFixture>
{
    [Fact]
    public async Task Admin_backs_up_downloads_and_the_copy_restores()
    {
        var admin = await api.LoginAsync("admin");
        var manager = await api.LoginAsync("manager1");

        Assert.Equal(HttpStatusCode.Forbidden, (await manager.PostAsync("/api/backups", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await manager.GetAsync("/api/backups")).StatusCode);

        var run = await (await admin.PostAsync("/api/backups", null)).BodyAsync();
        Assert.Equal("OK", run.GetProperty("status").GetString());
        Assert.True(run.GetProperty("encrypted").GetBoolean());
        var id = run.GetProperty("id").GetInt64();

        var status = await (await admin.GetAsync("/api/backups")).BodyAsync();
        Assert.False(status.GetProperty("stale").GetBoolean());
        Assert.True(status.GetProperty("encrypted").GetBoolean());
        Assert.Equal(id, status.GetProperty("runs")[0].GetProperty("id").GetInt64());

        var file = await admin.GetAsync($"/api/backups/{id}/file");
        Assert.Equal(HttpStatusCode.OK, file.StatusCode);
        var bytes = await file.Content.ReadAsByteArrayAsync();
        Assert.Equal("SGBK"u8.ToArray(), bytes[..4]);
        Assert.Equal(run.GetProperty("sha256").GetString(), Convert.ToHexStringLower(SHA256.HashData(bytes)));

        // The copy restores into a new database with the same members
        var backups = api.Services.GetRequiredService<BackupService>();
        var db = api.Services.GetRequiredService<Db>();
        var path = Path.Combine(backups.FolderPath, run.GetProperty("fileName").GetString()!);
        const string restored = "test_restored_backup";
        await using (var c = new NpgsqlConnection(db.TenantConnectionString("postgres")))
            await c.ExecuteAsync($"DROP DATABASE IF EXISTS {restored} WITH (FORCE)");
        await backups.RestoreAsync(path, restored);
        await using var original = await db.OpenTenantAsync("test-backup");
        await using var copy = new NpgsqlConnection(db.TenantConnectionString(restored));
        Assert.Equal(await original.ExecuteScalarAsync<long>("SELECT count(*) FROM member"), await copy.ExecuteScalarAsync<long>("SELECT count(*) FROM member"));
        Assert.Equal(await original.ExecuteScalarAsync<long>("SELECT count(*) FROM voucher_line"), await copy.ExecuteScalarAsync<long>("SELECT count(*) FROM voucher_line"));
        // Restoring never overwrites a database that exists
        await Assert.ThrowsAsync<InvalidOperationException>(() => backups.RestoreAsync(path, restored));
        NpgsqlConnection.ClearAllPools();
        await using (var c = new NpgsqlConnection(db.TenantConnectionString("postgres")))
            await c.ExecuteAsync($"DROP DATABASE IF EXISTS {restored} WITH (FORCE)");
    }
}

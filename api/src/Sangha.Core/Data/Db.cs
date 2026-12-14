using System.Collections.Concurrent;
using System.Data;
using Dapper;
using Npgsql;
using Sangha.Core.Common;

namespace Sangha.Core.Data;

public sealed class DbOptions
{
    /// <summary>Connection string to the catalog database (lists the sanghas).</summary>
    public string Catalog { get; set; } = "";

    /// <summary>
    /// Connection string template for tenant databases; {database} is replaced with
    /// the sangha's database name. Defaults to the catalog string with another database.
    /// </summary>
    public string? TenantTemplate { get; set; }
}

public sealed record SanghaEntry(int Id, string Code, string NameEn, string NameKn, string RegisteredAct, string DatabaseName, string Status);

/// <summary>
/// Opens connections to the catalog and to each sangha's own database.
/// One NpgsqlDataSource (connection pool) per database, created on first use.
/// </summary>
public sealed class Db : IAsyncDisposable
{
    private readonly DbOptions _options;
    private readonly NpgsqlDataSource _catalog;
    private readonly ConcurrentDictionary<string, NpgsqlDataSource> _tenants = new();
    private readonly ConcurrentDictionary<string, (SanghaEntry Entry, DateTime At)> _registry = new();
    private static readonly TimeSpan RegistryTtl = TimeSpan.FromMinutes(5);

    static Db()
    {
        DefaultTypeMap.MatchNamesWithUnderscores = true;
        SqlMapper.AddTypeHandler(new DateOnlyHandler());
        SqlMapper.AddTypeHandler(new NullableDateOnlyHandler());
    }

    public Db(DbOptions options)
    {
        _options = options;
        _catalog = NpgsqlDataSource.Create(options.Catalog);
    }

    public NpgsqlDataSource Catalog => _catalog;

    public async Task<SanghaEntry?> FindSanghaAsync(string code, CancellationToken ct = default)
    {
        code = code.Trim().ToLowerInvariant();
        if (_registry.TryGetValue(code, out var cached) && DateTime.UtcNow - cached.At < RegistryTtl)
        {
            return cached.Entry;
        }
        await using var conn = await _catalog.OpenConnectionAsync(ct);
        var entry = await conn.QuerySingleOrDefaultAsync<SanghaEntry>(new CommandDefinition(
            "SELECT id, code, name_en, name_kn, registered_act, database_name, status FROM sangha WHERE code = @code",
            new { code }, cancellationToken: ct));
        if (entry is not null) _registry[code] = (entry, DateTime.UtcNow);
        return entry;
    }

    public NpgsqlDataSource TenantSource(string databaseName) =>
        _tenants.GetOrAdd(databaseName, name => NpgsqlDataSource.Create(TenantConnectionString(name)));

    public string TenantConnectionString(string databaseName)
    {
        if (!string.IsNullOrWhiteSpace(_options.TenantTemplate))
        {
            return _options.TenantTemplate.Replace("{database}", databaseName);
        }
        return new NpgsqlConnectionStringBuilder(_options.Catalog) { Database = databaseName }.ConnectionString;
    }

    /// <summary>Open a connection to the given sangha's database; fails if the sangha is unknown or suspended.</summary>
    public async Task<NpgsqlConnection> OpenTenantAsync(string sanghaCode, CancellationToken ct = default)
    {
        var sangha = await FindSanghaAsync(sanghaCode, ct) ?? throw DomainException.NotFound("Sangha");
        if (sangha.Status != "ACTIVE")
        {
            throw DomainException.Forbidden("This sangha is not active");
        }
        return await TenantSource(sangha.DatabaseName).OpenConnectionAsync(ct);
    }

    public async ValueTask DisposeAsync()
    {
        await _catalog.DisposeAsync();
        foreach (var source in _tenants.Values) await source.DisposeAsync();
    }

    private sealed class DateOnlyHandler : SqlMapper.TypeHandler<DateOnly>
    {
        public override void SetValue(IDbDataParameter parameter, DateOnly value)
        {
            parameter.DbType = DbType.Date;
            parameter.Value = value;
        }

        public override DateOnly Parse(object value) => value switch
        {
            DateOnly d => d,
            DateTime dt => DateOnly.FromDateTime(dt),
            _ => DateOnly.Parse(value.ToString()!)
        };
    }

    private sealed class NullableDateOnlyHandler : SqlMapper.TypeHandler<DateOnly?>
    {
        public override void SetValue(IDbDataParameter parameter, DateOnly? value)
        {
            parameter.DbType = DbType.Date;
            parameter.Value = value.HasValue ? value.Value : DBNull.Value;
        }

        public override DateOnly? Parse(object value) => value switch
        {
            null or DBNull => null,
            DateOnly d => d,
            DateTime dt => DateOnly.FromDateTime(dt),
            _ => DateOnly.Parse(value.ToString()!)
        };
    }
}

public static class DbExtensions
{
    /// <summary>Run work in a transaction and translate ledger-rule errors.</summary>
    public static async Task<T> InTransactionAsync<T>(this NpgsqlConnection conn, Func<NpgsqlTransaction, Task<T>> work, CancellationToken ct = default)
    {
        await using var tx = await conn.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        try
        {
            var result = await work(tx);
            await tx.CommitAsync(ct);
            return result;
        }
        catch (PostgresException ex)
        {
            await SafeRollback(tx);
            throw PgErrors.Translate(ex);
        }
        catch
        {
            await SafeRollback(tx);
            throw;
        }
    }

    private static async Task SafeRollback(NpgsqlTransaction tx)
    {
        try { await tx.RollbackAsync(); } catch (InvalidOperationException) { /* already completed */ }
    }
}

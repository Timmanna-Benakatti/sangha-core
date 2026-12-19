using System.Collections.Concurrent;
using System.Diagnostics;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Threading.Channels;
using Azure.Monitor.OpenTelemetry.AspNetCore;
using Npgsql;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

namespace Sangha.Api.Infrastructure;

/// <summary>
/// Where logs go, so a problem can be traced quickly:
/// - Application Insights, when a connection string is set (ApplicationInsights:ConnectionString or
///   APPLICATIONINSIGHTS_CONNECTION_STRING): requests, SQL and SMS calls, exceptions and every log line.
/// - Daily files in Logging:File:Path (default "logs"), one JSON object per line, kept Logging:File:RetainDays (30).
/// - The console (JSON outside Development, so `docker logs` can be searched).
/// - The last 1,000 warnings and errors in memory, for the System log screen.
/// Every line written during a request carries its reference (the one shown to the user), the sangha, user and branch.
/// </summary>
public static class Observability
{
    public const string ServiceName = "sangha-core";

    public static WebApplicationBuilder AddSanghaObservability(this WebApplicationBuilder builder)
    {
        var config = builder.Configuration;
        var logging = builder.Logging;
        logging.Configure(o => o.ActivityTrackingOptions = ActivityTrackingOptions.TraceId | ActivityTrackingOptions.SpanId);

        if (!builder.Environment.IsDevelopment())
        {
            logging.ClearProviders();
            logging.AddJsonConsole(o =>
            {
                o.IncludeScopes = true;
                o.UseUtcTimestamp = true;
                o.TimestampFormat = "yyyy-MM-ddTHH:mm:ss.fffZ ";
                o.JsonWriterOptions = new JsonWriterOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
            });
        }

        var file = config.GetSection("Logging:File");
        if (file.GetValue("Enabled", true))
        {
            var folder = file.GetValue<string>("Path") ?? "logs";
            if (!Path.IsPathRooted(folder)) folder = Path.Combine(builder.Environment.ContentRootPath, folder);
            logging.AddProvider(new FileLoggerProvider(folder, file.GetValue("RetainDays", 30)));
        }
        builder.Services.AddSingleton<RecentLog>();
        builder.Services.AddSingleton<ILoggerProvider>(sp => new RecentLogProvider(sp.GetRequiredService<RecentLog>()));

        var aiConnection = config["ApplicationInsights:ConnectionString"] ?? config["APPLICATIONINSIGHTS_CONNECTION_STRING"];
        if (!string.IsNullOrWhiteSpace(aiConnection))
        {
            builder.Services.AddOpenTelemetry()
                .ConfigureResource(r => r.AddService(ServiceName, serviceInstanceId: Environment.MachineName))
                .UseAzureMonitor(o => o.ConnectionString = aiConnection)
                .WithTracing(t => t.AddNpgsql());
        }
        return builder;
    }

    /// <summary>Errors outside any request (a background task, a timer) still reach the logs.</summary>
    public static void LogUnhandled(this WebApplication app)
    {
        var log = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("Unhandled");
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            log.LogCritical(e.ExceptionObject as Exception, "Unhandled exception; the service is stopping: {Terminating}", e.IsTerminating);
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            log.LogError(e.Exception, "Background task failed and nobody waited for it");
            e.SetObserved();
        };
        var lifetime = app.Services.GetRequiredService<IHostApplicationLifetime>();
        lifetime.ApplicationStarted.Register(() => log.LogInformation("Sangha service started ({Environment}, version {Version})",
            app.Environment.EnvironmentName, typeof(Observability).Assembly.GetName().Version));
        lifetime.ApplicationStopping.Register(() => log.LogInformation("Sangha service stopping"));
    }

    /// <summary>The short reference shown to the user for a request; the start of its trace id in Application Insights.</summary>
    public static string RefOf(HttpContext context) =>
        context.Items["ref"] as string ?? (Activity.Current?.TraceId.ToHexString() ?? context.TraceIdentifier)[..8].ToUpperInvariant();
}

/// <summary>
/// One line per request that matters: every change (POST, PUT, PATCH, DELETE), every refusal or failure, and any slow read.
/// Paths only; query strings and bodies are never logged, as they can hold names, mobiles and Aadhaar digits.
/// </summary>
public sealed class RequestLogMiddleware(RequestDelegate next, ILogger<RequestLogMiddleware> log)
{
    private const int SlowMs = 2000;

    public async Task InvokeAsync(HttpContext context)
    {
        var path = context.Request.Path.Value ?? "";
        if (!path.StartsWith("/api/", StringComparison.Ordinal) || path is "/api/health" or "/api/client-errors")
        {
            await next(context);
            return;
        }

        var reference = (Activity.Current?.TraceId.ToHexString() ?? Guid.NewGuid().ToString("N"))[..8].ToUpperInvariant();
        context.Items["ref"] = reference;
        context.Response.Headers["X-Ref"] = reference;
        Activity.Current?.SetTag("sangha.ref", reference);

        var started = Stopwatch.GetTimestamp();
        using var scope = log.BeginScope(new Dictionary<string, object> { ["Ref"] = reference });
        try
        {
            await next(context);
        }
        finally
        {
            var ms = (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            Write(context, path, ms);
        }
    }

    private void Write(HttpContext context, string path, long ms)
    {
        var method = context.Request.Method;
        var status = context.Response.StatusCode;
        var route = (context.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText ?? path;
        var code = context.Items["error.code"] as string;
        var detail = context.Items["error.detail"] as string;
        var user = context.User.FindFirstValue("name") ?? context.User.FindFirstValue(ClaimTypes.Name) ?? "-";
        var sangha = context.User.FindFirstValue("sangha") ?? "-";
        var branch = context.Request.Headers["X-Branch-Id"].ToString() is { Length: > 0 } b ? b : "-";
        code ??= "-";
        detail ??= status == 401 ? "not signed in or sign-in expired" : "-";

        if (status >= 500)
            log.LogError("{Method} {Route} failed with {Status} {Code} in {Ms} ms ({Path}, sangha {Sangha}, branch {Branch}, user {User})", method, route, status, code, ms, path, sangha, branch, user);
        // Someone tried what their role does not allow, or too many attempts: worth a look. Other refusals
        // (signed out, no cash drawer, balance too low) are everyday answers, kept in the files only.
        else if (status == 429 || (status == 403 && code == "FORBIDDEN"))
            log.LogWarning("{Method} {Route} refused {Status} {Code}: {Detail} ({Path}, sangha {Sangha}, branch {Branch}, user {User})", method, route, status, code, detail, path, sangha, branch, user);
        else if (status >= 400)
            log.LogInformation("{Method} {Route} refused {Status} {Code}: {Detail} ({Path}, sangha {Sangha}, branch {Branch}, user {User})", method, route, status, code, detail, path, sangha, branch, user);
        else if (method != "GET" && method != "HEAD" && method != "OPTIONS")
            log.LogInformation("{Method} {Route} {Status} in {Ms} ms ({Path}, sangha {Sangha}, branch {Branch}, user {User})", method, route, status, ms, path, sangha, branch, user);
        else if (ms >= SlowMs)
            log.LogWarning("Slow: {Method} {Route} took {Ms} ms ({Path}, sangha {Sangha}, branch {Branch}, user {User})", method, route, ms, path, sangha, branch, user);
    }
}

/// <summary>After sign-in is known: every log line in the request says which sangha, user and branch it was for.</summary>
public sealed class LogContextMiddleware(RequestDelegate next, ILogger<LogContextMiddleware> log)
{
    public async Task InvokeAsync(HttpContext context)
    {
        if (context.User.Identity?.IsAuthenticated != true)
        {
            await next(context);
            return;
        }
        var state = new Dictionary<string, object>
        {
            ["Sangha"] = context.User.FindFirstValue("sangha") ?? "",
            ["UserId"] = context.User.FindFirstValue(JwtRegisteredClaimNames.Sub) ?? context.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "",
            ["User"] = context.User.FindFirstValue("name") ?? context.User.FindFirstValue(ClaimTypes.Name) ?? "",
            ["Branch"] = context.Request.Headers["X-Branch-Id"].ToString(),
        };
        foreach (var (k, v) in state) Activity.Current?.SetTag("sangha." + k.ToLowerInvariant(), v);
        using var scope = log.BeginScope(state);
        await next(context);
    }
}

/// <summary>A log line kept for the System log screen.</summary>
public sealed record RecentEntry(DateTimeOffset At, string Level, string Category, string Message, string? Exception,
    string? Ref, string? Sangha, string? User);

/// <summary>The last 1,000 warnings and errors since the service started.</summary>
public sealed class RecentLog
{
    private const int Keep = 1000;
    private readonly ConcurrentQueue<RecentEntry> _items = new();
    public DateTimeOffset Since { get; } = DateTimeOffset.UtcNow;

    public void Add(RecentEntry e)
    {
        _items.Enqueue(e);
        while (_items.Count > Keep && _items.TryDequeue(out _)) { }
    }

    public IReadOnlyList<RecentEntry> Snapshot() => _items.Reverse().ToList();
}

internal static class ScopeReader
{
    /// <summary>Collects the key/value pairs of every active scope (Ref, Sangha, User, Branch...).</summary>
    public static Dictionary<string, object?> Read(IExternalScopeProvider? scopes)
    {
        var values = new Dictionary<string, object?>();
        scopes?.ForEachScope((scope, acc) =>
        {
            if (scope is IEnumerable<KeyValuePair<string, object>> pairs)
                foreach (var (k, v) in pairs)
                    if (!k.StartsWith('{')) acc[k] = v;
        }, values);
        return values;
    }

    /// <summary>The named values of a message ({Sangha}, {Ref}...), ignoring the template itself.</summary>
    public static IEnumerable<KeyValuePair<string, object?>> StateOf<TState>(TState state) =>
        state is IEnumerable<KeyValuePair<string, object?>> kv ? kv.Where(p => p.Key != "{OriginalFormat}") : [];
}

public sealed class RecentLogProvider(RecentLog store) : ILoggerProvider, ISupportExternalScope
{
    private IExternalScopeProvider? _scopes;
    public void SetScopeProvider(IExternalScopeProvider scopeProvider) => _scopes = scopeProvider;
    public ILogger CreateLogger(string categoryName) => new Logger(this, categoryName);
    public void Dispose() { }

    private sealed class Logger(RecentLogProvider p, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => p._scopes?.Push(state);
        public bool IsEnabled(LogLevel level) => level >= LogLevel.Warning;

        public void Log<TState>(LogLevel level, EventId id, TState state, Exception? ex, Func<TState, Exception?, string> format)
        {
            if (!IsEnabled(level)) return;
            var scope = ScopeReader.Read(p._scopes);
            foreach (var (k, v) in ScopeReader.StateOf(state)) scope.TryAdd(k, v);
            p.Store(new RecentEntry(DateTimeOffset.UtcNow, level.ToString(), category, format(state, ex), ex?.ToString(),
                scope.GetValueOrDefault("Ref")?.ToString(), Blank(scope.GetValueOrDefault("Sangha")), Blank(scope.GetValueOrDefault("User"))));
        }

        private static string? Blank(object? v) => v?.ToString() is { Length: > 0 } s ? s : null;
    }

    private void Store(RecentEntry e) => store.Add(e);
}

/// <summary>
/// Daily log files (sangha-yyyyMMdd.log), one JSON object per line: time, level, category, message, the values in the
/// message and its scopes (Ref, Sangha, User, Branch), and the exception. Written on a background thread; old files pruned.
/// </summary>
public sealed class FileLoggerProvider : ILoggerProvider, ISupportExternalScope
{
    private readonly string _folder;
    private readonly int _retainDays;
    private readonly Channel<string> _lines = Channel.CreateBounded<string>(new BoundedChannelOptions(20_000) { FullMode = BoundedChannelFullMode.DropOldest });
    private readonly Task _writer;
    private IExternalScopeProvider? _scopes;
    private static readonly JsonSerializerOptions Json = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public FileLoggerProvider(string folder, int retainDays)
    {
        _folder = folder;
        _retainDays = Math.Max(1, retainDays);
        Directory.CreateDirectory(folder);
        _writer = Task.Run(WriteLoopAsync);
    }

    public void SetScopeProvider(IExternalScopeProvider scopeProvider) => _scopes = scopeProvider;
    public ILogger CreateLogger(string categoryName) => new Logger(this, categoryName);

    public void Dispose()
    {
        _lines.Writer.TryComplete();
        try { _writer.Wait(TimeSpan.FromSeconds(3)); } catch { /* shutting down */ }
    }

    private async Task WriteLoopAsync()
    {
        string? day = null;
        StreamWriter? w = null;
        try
        {
            while (await _lines.Reader.WaitToReadAsync())
            {
                while (_lines.Reader.TryRead(out var line))
                {
                    var today = DateTime.UtcNow.ToString("yyyyMMdd");
                    // A new day, or someone deleted or moved today's file: start a fresh one
                    if (today != day || !File.Exists(Path.Combine(_folder, $"sangha-{day}.log")))
                    {
                        if (w is not null) await w.DisposeAsync();
                        day = today;
                        w = new StreamWriter(new FileStream(Path.Combine(_folder, $"sangha-{day}.log"), FileMode.Append, FileAccess.Write, FileShare.ReadWrite));
                        Prune();
                    }
                    await w!.WriteLineAsync(line);
                }
                await w!.FlushAsync();
            }
        }
        catch { /* the log must never take the service down */ }
        finally { if (w is not null) await w.DisposeAsync(); }
    }

    private void Prune()
    {
        try
        {
            foreach (var f in Directory.GetFiles(_folder, "sangha-*.log"))
                if (File.GetLastWriteTimeUtc(f) < DateTime.UtcNow.AddDays(-_retainDays)) File.Delete(f);
        }
        catch { /* best effort */ }
    }

    private sealed class Logger(FileLoggerProvider p, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => p._scopes?.Push(state);

        public bool IsEnabled(LogLevel level) => level >= LogLevel.Information &&
            !(level < LogLevel.Warning && (category.StartsWith("Microsoft.", StringComparison.Ordinal) || category.StartsWith("System.", StringComparison.Ordinal)));

        public void Log<TState>(LogLevel level, EventId id, TState state, Exception? ex, Func<TState, Exception?, string> format)
        {
            if (!IsEnabled(level)) return;
            var entry = new Dictionary<string, object?>
            {
                ["at"] = DateTimeOffset.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.fffZ"),
                ["level"] = level.ToString(),
                ["category"] = category,
                ["message"] = format(state, ex),
            };
            foreach (var (k, v) in ScopeReader.Read(p._scopes)) entry[k] = v?.ToString();
            foreach (var (k, v) in ScopeReader.StateOf(state)) entry.TryAdd(k, v?.ToString());
            if (Activity.Current is { } a) entry.TryAdd("TraceId", a.TraceId.ToHexString());
            if (ex is not null) entry["exception"] = ex.ToString();
            p._lines.Writer.TryWrite(JsonSerializer.Serialize(entry, Json));
        }
    }
}

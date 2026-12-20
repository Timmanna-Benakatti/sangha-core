using Sangha.Api.Bank;
using Sangha.Core.Bank;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;
using Npgsql;
using Sangha.Api;
using Sangha.Api.Backups;
using Sangha.Api.Endpoints;
using Sangha.Api.Infrastructure;
using Sangha.Api.Sms;
using Sangha.Core.Data;

var builder = WebApplication.CreateBuilder(args);
builder.AddSanghaObservability();

var dbOptions = builder.Configuration.GetSection("Database").Get<DbOptions>() ?? new DbOptions();
var authOptions = builder.Configuration.GetSection("Auth").Get<AuthOptions>() ?? new AuthOptions();

builder.Services.AddSingleton(dbOptions);
builder.Services.AddSingleton(sp => new Db(sp.GetRequiredService<DbOptions>()));
builder.Services.AddSingleton(authOptions);
builder.Services.AddSingleton<TokenService>();
var backupOptions = builder.Configuration.GetSection("Backup").Get<BackupOptions>() ?? new BackupOptions();
builder.Services.AddSingleton(backupOptions);
builder.Services.AddSingleton<BackupService>();
// Command-line runs (migrate, backup, restore) do their job and exit; only the server keeps the nightly timer
if (args.Length == 0) builder.Services.AddHostedService<BackupScheduler>();
var smsOptions = builder.Configuration.GetSection("Sms").Get<SmsOptions>() ?? new SmsOptions();
builder.Services.AddSingleton(smsOptions);
builder.Services.AddHttpClient("sms");
builder.Services.AddSingleton<ISmsGateway, HttpSmsGateway>();
builder.Services.AddSingleton<SmsRunner>();
if (args.Length == 0) builder.Services.AddHostedService<SmsDispatcher>();
// Bank payments (ICICI or Axis): simulated until the bank shares its specifications
var bankOptions = builder.Configuration.GetSection("Bank").Get<BankOptions>() ?? new BankOptions();
builder.Services.AddSingleton(bankOptions);
builder.Services.AddSingleton<SimulatedBankGateway>();
builder.Services.AddSingleton<LiveBankGateway>();
builder.Services.AddSingleton<IBankGateway, RoutingBankGateway>();
builder.Services.AddSingleton<BankRunner>();
if (args.Length == 0) builder.Services.AddHostedService<BankDispatcher>();
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ApiContext>();
builder.Services.AddOpenApi();

builder.Services.ConfigureHttpJsonOptions(o =>
{
    o.SerializerOptions.Converters.Add(new MoneyJsonConverter());
});

builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(o =>
    {
        o.MapInboundClaims = false;
        o.TokenValidationParameters = new TokenValidationParameters
        {
            ValidIssuer = authOptions.Issuer,
            ValidAudience = authOptions.Issuer,
            IssuerSigningKey = authOptions.Key(),
            ClockSkew = TimeSpan.FromMinutes(1),
            NameClaimType = "name"
        };
    });
builder.Services.AddAuthorization();

// Slow down password guessing: a few login attempts per minute per client address
var loginsPerMinute = builder.Configuration.GetValue("Auth:LoginsPerMinute", 10);
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.AddPolicy("login", context => RateLimitPartition.GetFixedWindowLimiter(
        context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = loginsPerMinute, Window = TimeSpan.FromMinutes(1) }));
    // Browser error reports: enough to see a problem, not enough to flood the log
    o.AddPolicy("client-errors", context => RateLimitPartition.GetFixedWindowLimiter(
        context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 20, Window = TimeSpan.FromMinutes(1) }));
});

var corsOrigins = builder.Configuration.GetSection("Cors:Origins").Get<string[]>() ?? [];
builder.Services.AddCors(o => o.AddDefaultPolicy(p => p.WithOrigins(corsOrigins).AllowAnyHeader().AllowAnyMethod()));

var app = builder.Build();
app.LogUnhandled();

// Command-line tools: `migrate` upgrades every sangha; `demo` builds the demo sangha;
// `backup` copies every database now; `restore <file> <new_database>` brings a copy back into a new database
if (args.Length > 0 && args[0] is "migrate" or "demo")
{
    await Setup.RunCommandAsync(app, args[0]);
    return;
}
if (args.Length > 0 && args[0] is "backup" or "restore")
{
    Environment.ExitCode = await BackupCommands.RunAsync(app, args);
    return;
}

if (app.Configuration.GetValue<bool>("Demo:AutoSeed"))
{
    await Setup.RunCommandAsync(app, "demo");
}

app.UseMiddleware<RequestLogMiddleware>();
app.UseMiddleware<ErrorMiddleware>();
app.UseDefaultFiles();
app.UseStaticFiles();
app.UseCors();
app.UseRateLimiter();
app.UseAuthentication();
app.UseMiddleware<LogContextMiddleware>();
app.UseAuthorization();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.MapGet("/health", async (Db db) =>
{
    await using var conn = await db.Catalog.OpenConnectionAsync();
    return Results.Ok(new { status = "ok" });
}).AllowAnonymous();

app.MapSanghaApi();

// The React app handles its own routes; unknown non-API paths return index.html
app.MapFallbackToFile("index.html");

app.Run();

public partial class Program;

using Sangha.Api.Infrastructure;

namespace Sangha.Api.Endpoints;

/// <summary>What the browser saw go wrong.</summary>
public sealed record ClientError(string? Kind, string? Message, string? Stack, string? Page, string? Ref, string? Component);

public static class ObservabilityEndpoints
{
    private static string Cut(string? s, int max) => string.IsNullOrEmpty(s) ? "" : s.Length > max ? s[..max] : s;

    /// <summary>Browser errors (a page that crashed, a script error) and the System log screen.</summary>
    public static void MapObservability(this RouteGroupBuilder api, RouteGroupBuilder secured)
    {
        // Open to signed-out pages too (the login screen can fail); limited per address so it cannot flood the log
        api.MapPost("/client-errors", (ClientError e, HttpContext http, ILoggerFactory logs) =>
        {
            var reference = Observability.RefOf(http);
            var log = logs.CreateLogger("Browser");
            using var scope = log.BeginScope(new Dictionary<string, object>
            {
                ["Ref"] = reference,
                ["Sangha"] = http.User.FindFirst("sangha")?.Value ?? "",
                ["User"] = http.User.FindFirst("name")?.Value ?? "",
                ["UserAgent"] = Cut(http.Request.Headers.UserAgent.ToString(), 300),
            });
            log.LogWarning("Browser {Kind} on {Page}: {Message} (report {Ref}, related request {ApiRef})\n{Stack}{Component}",
                Cut(e.Kind, 40), Cut(e.Page, 200), Cut(e.Message, 500), reference, string.IsNullOrEmpty(e.Ref) ? "-" : Cut(e.Ref, 20),
                Cut(e.Stack, 3000),
                string.IsNullOrEmpty(e.Component) ? "" : "\nIn: " + Cut(e.Component, 1500));
            return Results.Ok(new { @ref = reference });
        }).AllowAnonymous().RequireRateLimiting("client-errors");

        // Recent warnings and errors for this sangha (and the service itself), newest first
        secured.MapGet("/system/log", async (string? level, string? q, ApiContext ctx, RecentLog recent) =>
        {
            var (_, rc) = await ctx.ForBranchAsync();
            rc.Require("settings.edit");
            var sangha = ctx.SanghaCode;
            var items = recent.Snapshot()
                .Where(e => e.Sangha is null || e.Sangha == sangha)
                .Where(e => level != "error" || e.Level is "Error" or "Critical")
                .Where(e => string.IsNullOrWhiteSpace(q)
                    || e.Message.Contains(q, StringComparison.OrdinalIgnoreCase)
                    || (e.Ref?.Equals(q.Trim(), StringComparison.OrdinalIgnoreCase) ?? false))
                .Take(300)
                .ToList();
            return Results.Ok(new { since = recent.Since, items });
        });
    }
}

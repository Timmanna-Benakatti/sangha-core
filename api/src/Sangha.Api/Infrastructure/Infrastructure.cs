using System.Globalization;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Identity;
using Microsoft.IdentityModel.Tokens;
using Npgsql;
using Sangha.Core.Common;
using Sangha.Core.Data;
using Sangha.Core.Platform;

namespace Sangha.Api.Infrastructure;

/// <summary>Money goes over the wire as a string with two decimals ("1250.00"), never as a float.</summary>
public sealed class MoneyJsonConverter : JsonConverter<decimal>
{
    public override decimal Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.String)
        {
            var s = reader.GetString();
            if (decimal.TryParse(s, NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var d)) return d;
            throw new JsonException($"'{s}' is not a valid amount");
        }
        return reader.GetDecimal();
    }

    // Money always shows two places; gram weights (three places) and rates keep what they have, up to four
    public override void Write(Utf8JsonWriter writer, decimal value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.ToString("0.00##", CultureInfo.InvariantCulture));
}

public sealed class AuthOptions
{
    public string Issuer { get; set; } = "sangha-core";
    public string SigningKey { get; set; } = "";
    public int TokenMinutes { get; set; } = 600;

    public SymmetricSecurityKey Key()
    {
        if (Encoding.UTF8.GetByteCount(SigningKey) < 32)
            throw new InvalidOperationException("Auth:SigningKey must be set to at least 32 characters (use an environment variable or secret store).");
        return new SymmetricSecurityKey(Encoding.UTF8.GetBytes(SigningKey));
    }
}

public sealed class TokenService(AuthOptions options)
{
    public (string Token, DateTime ExpiresAt) Issue(string sanghaCode, UserRow user)
    {
        var expires = DateTime.UtcNow.AddMinutes(options.TokenMinutes);
        var token = new JwtSecurityToken(
            issuer: options.Issuer,
            audience: options.Issuer,
            claims:
            [
                new Claim(JwtRegisteredClaimNames.Sub, user.Id.ToString(CultureInfo.InvariantCulture)),
                new Claim("sangha", sanghaCode),
                new Claim(JwtRegisteredClaimNames.Name, user.FullName),
                new Claim(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString("N"))
            ],
            expires: expires,
            signingCredentials: new SigningCredentials(options.Key(), SecurityAlgorithms.HmacSha256));
        return (new JwtSecurityTokenHandler().WriteToken(token), expires);
    }
}

public static class Passwords
{
    private static readonly PasswordHasher<object> Hasher = new();
    private static readonly object User = new();

    public static string Hash(string password) => Hasher.HashPassword(User, password);

    public static bool Verify(string hash, string password)
    {
        if (string.IsNullOrEmpty(hash) || hash.StartsWith('!')) return false;
        return Hasher.VerifyHashedPassword(User, hash, password) != PasswordVerificationResult.Failed;
    }

    public static void EnsureStrong(string password, string? username = null)
    {
        if (username is not null && password.Contains(username, StringComparison.OrdinalIgnoreCase))
            throw new DomainException("WEAK_PASSWORD", "Password must not contain your username");
        if (password.Length < 8 || !password.Any(char.IsDigit) || !password.Any(char.IsLetter))
            throw new DomainException("WEAK_PASSWORD", "Password needs at least 8 characters with letters and digits");
    }
}

/// <summary>
/// Per-request access to the caller's sangha database and their role at the chosen branch.
/// The tenant connection is opened once per request and closed at the end.
/// </summary>
public sealed class ApiContext(IHttpContextAccessor http, Db db) : IAsyncDisposable
{
    private NpgsqlConnection? _conn;
    private RequestContext? _ctx;

    public string SanghaCode =>
        http.HttpContext?.User.FindFirstValue("sangha") ?? throw DomainException.Forbidden("Not signed in");

    public long UserId =>
        long.Parse(http.HttpContext?.User.FindFirstValue(JwtRegisteredClaimNames.Sub)
                   ?? http.HttpContext?.User.FindFirstValue(ClaimTypes.NameIdentifier)
                   ?? throw DomainException.Forbidden("Not signed in"), CultureInfo.InvariantCulture);

    public async Task<NpgsqlConnection> ConnectionAsync()
    {
        if (_conn is null)
        {
            _conn = await db.OpenTenantAsync(SanghaCode, http.HttpContext?.RequestAborted ?? default);
            await _conn.TagClientAsync(http.HttpContext);
        }
        return _conn;
    }

    /// <summary>Resolves the X-Branch-Id header against the user's branch roles.</summary>
    public async Task<(NpgsqlConnection Conn, RequestContext Ctx)> ForBranchAsync()
    {
        var conn = await ConnectionAsync();
        if (_ctx is not null) return (conn, _ctx);

        var header = http.HttpContext?.Request.Headers["X-Branch-Id"].ToString();
        if (!short.TryParse(header, NumberStyles.Integer, CultureInfo.InvariantCulture, out var branchId))
            throw new DomainException("BRANCH_REQUIRED", "Send the X-Branch-Id header", 400);

        var user = await IdentityStore.GetUserAsync(conn, UserId);
        if (user is null || user.Status != "ACTIVE") throw DomainException.Forbidden("Your account is not active");
        // A temporary password opens only the change-password screen
        if (user.MustChangePassword)
            throw new DomainException("PASSWORD_CHANGE_REQUIRED", "Choose your own password before you continue", 403);

        var access = (await IdentityStore.BranchesAsync(conn, UserId)).FirstOrDefault(b => b.Id == branchId)
                     ?? throw DomainException.Forbidden("You have no role at this branch");
        _ctx = new RequestContext(SanghaCode, UserId, access.Id, access.Code, access.Role, access.Permissions.ToHashSet());
        return (conn, _ctx);
    }

    public async ValueTask DisposeAsync()
    {
        if (_conn is not null) await _conn.DisposeAsync();
    }
}

/// <summary>Turns domain and database errors into RFC 9457 problem responses with a stable code.</summary>
public sealed class ErrorMiddleware(RequestDelegate next, ILogger<ErrorMiddleware> logger)
{
    public async Task InvokeAsync(HttpContext context)
    {
        try
        {
            await next(context);
        }
        catch (DomainException ex)
        {
            await WriteAsync(context, ex.Status, ex.Code, ex.Message);
        }
        catch (PostgresException ex) when (PgErrors.Translate(ex) is DomainException dex)
        {
            await WriteAsync(context, dex.Status, dex.Code, dex.Message);
        }
        catch (BadHttpRequestException ex)
        {
            await WriteAsync(context, 400, "BAD_REQUEST", ex.Message);
        }
        catch (JsonException ex)
        {
            await WriteAsync(context, 400, "BAD_REQUEST", ex.Message);
        }
        catch (PostgresException ex)
        {
            // A database error the rules above do not explain: log the parts that tell what broke
            logger.LogError(ex, "Database error {SqlState} on {Method} {Path}: {Detail} (table {Table}, constraint {Constraint})",
                ex.SqlState, context.Request.Method, context.Request.Path, ex.MessageText, ex.TableName, ex.ConstraintName);
            if (!context.Response.HasStarted) await WriteAsync(context, 500, "SERVER_ERROR", "Something went wrong. The error has been logged.");
        }
        catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
        {
            // The browser went away; nothing to answer
        }
        catch (Exception ex) when (!context.Response.HasStarted)
        {
            logger.LogError(ex, "Unhandled error on {Method} {Path}", context.Request.Method, context.Request.Path);
            await WriteAsync(context, 500, "SERVER_ERROR", "Something went wrong. The error has been logged.");
        }
    }

    private static Task WriteAsync(HttpContext context, int status, string code, string detail)
    {
        // Kept for the request log line; the reference goes back to the user so the log can be found from a screenshot
        context.Items["error.code"] = code;
        context.Items["error.detail"] = detail;
        context.Response.StatusCode = status;
        context.Response.ContentType = "application/problem+json";
        return context.Response.WriteAsJsonAsync(new
        {
            type = "about:blank",
            title = code,
            status,
            detail,
            code,
            @ref = Observability.RefOf(context)
        }, options: null, contentType: "application/problem+json");
    }
}

public static class ClientTagging
{
    /// <summary>
    /// Tells the database where this request came from; audit_log fills client_ip and user_agent from it.
    /// Session settings are cleared when the connection goes back to the pool.
    /// </summary>
    public static async Task TagClientAsync(this NpgsqlConnection conn, HttpContext? http)
    {
        if (http is null) return;
        var ip = http.Connection.RemoteIpAddress?.ToString() ?? "";
        if (ip.StartsWith("::ffff:", StringComparison.Ordinal)) ip = ip[7..];
        var agent = http.Request.Headers.UserAgent.ToString();
        await using var cmd = new NpgsqlCommand("SELECT set_config('app.client_ip', $1, false), set_config('app.user_agent', $2, false)", conn);
        cmd.Parameters.AddWithValue(ip);
        cmd.Parameters.AddWithValue(agent.Length > 200 ? agent[..200] : agent);
        await cmd.ExecuteNonQueryAsync();
    }
}

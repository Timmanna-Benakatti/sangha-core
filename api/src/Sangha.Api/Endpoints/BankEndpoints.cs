using Sangha.Api.Bank;
using Sangha.Api.Infrastructure;
using Sangha.Core.Bank;
using Sangha.Core.Data;

namespace Sangha.Api.Endpoints;

public sealed record BankValidateHook(string Van, decimal Amount);
public sealed record SimulatedUnknown(decimal Amount);

public static class BankEndpoints
{
    public static void MapBank(this RouteGroupBuilder api, RouteGroupBuilder secured)
    {
        // ---- settings
        secured.MapGet("/bank/settings", async (ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await BankService.SettingsAsync(conn, rc));
        });
        secured.MapPut("/bank/settings", async (BankSettingsInput req, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await BankService.SaveSettingsAsync(conn, rc, req));
        });
        secured.MapGet("/bank/summary", async (ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await BankService.SummaryAsync(conn, rc));
        });

        // ---- members' bank accounts
        secured.MapGet("/members/{memberId:long}/bank-accounts", async (long memberId, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await BankService.MemberBankAsync(conn, rc, memberId));
        });
        secured.MapPost("/members/{memberId:long}/bank-accounts", async (long memberId, MemberBankInput req, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await BankService.AddBankAccountAsync(conn, rc, memberId, req));
        });
        secured.MapPost("/bank-accounts/{id:long}/verify", async (long id, ApiContext ctx, IBankGateway gateway, HttpContext http) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await BankService.VerifyBankAccountAsync(conn, rc, gateway, id, http.RequestAborted));
        });
        secured.MapPost("/bank-accounts/{id:long}/accept-name", async (long id, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await BankService.AcceptNameAsync(conn, rc, id));
        });
        secured.MapPost("/bank-accounts/{id:long}/primary", async (long id, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            await BankService.PrimaryAsync(conn, rc, id);
            return Results.NoContent();
        });
        secured.MapDelete("/bank-accounts/{id:long}", async (long id, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            await BankService.RemoveAsync(conn, rc, id);
            return Results.NoContent();
        });

        // ---- payments out
        secured.MapGet("/bank/payments", async (string? status, long? memberId, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await BankService.PaymentsAsync(conn, rc, status, memberId));
        });
        secured.MapGet("/bank/payments/{id:long}", async (long id, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            rc.Require("member.view");
            return Results.Ok(await BankService.PaymentAsync(conn, id));
        });
        secured.MapPost("/bank/payments", async (PaymentInput req, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await BankService.PrepareAsync(conn, rc, req));
        });
        secured.MapPost("/bank/payments/{id:long}/approve", async (long id, ApiContext ctx, IBankGateway gateway, HttpContext http) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await BankService.ApproveAsync(conn, rc, gateway, id, http.RequestAborted));
        });
        secured.MapPost("/bank/payments/{id:long}/reject", async (long id, PaymentReject req, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await BankService.RejectAsync(conn, rc, id, req));
        });
        secured.MapPost("/bank/payments/{id:long}/cancel", async (long id, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await BankService.CancelAsync(conn, rc, id));
        });
        // "Check with the bank" now, instead of waiting for the background check
        secured.MapPost("/bank/refresh", async (ApiContext ctx, BankRunner runner, HttpContext http) =>
        {
            var (_, rc) = await ctx.ForBranchAsync();
            rc.Require("txn.post");
            var r = await runner.RunAsync(ctx.SanghaCode, http.RequestAborted);
            return Results.Ok(new { paid = r.Paid, failed = r.Failed, posted = r.Posted });
        });

        // ---- money in
        secured.MapGet("/bank/inward", async (string? status, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await BankService.InwardListAsync(conn, rc, status));
        });
        secured.MapPost("/bank/inward/{id:long}/place", async (long id, InwardPlace req, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await BankService.PlaceAsync(conn, rc, id, req));
        });
        secured.MapPost("/bank/inward/{id:long}/return", async (long id, InwardReturn req, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await BankService.ReturnInwardAsync(conn, rc, id, req));
        });
        secured.MapPost("/bank/simulate/credit", async (SimulatedCredit req, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await BankService.SimulateCreditAsync(conn, rc, req));
        });
        secured.MapPost("/bank/simulate/unknown-credit", async (SimulatedUnknown req, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await BankService.SimulateUnknownCreditAsync(conn, rc, req.Amount));
        });

        // ---- statement
        secured.MapGet("/bank/statement", async (string? show, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await BankService.StatementAsync(conn, rc, show));
        });
        secured.MapPost("/bank/statement/fetch", async (ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await BankService.FetchStatementAsync(conn, rc));
        });
        secured.MapPost("/bank/statement/{id:long}/post", async (long id, StatementPost req, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await BankService.PostLineAsync(conn, rc, id, req));
        });
        secured.MapPost("/bank/statement/{id:long}/ignore", async (long id, StatementIgnore req, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await BankService.IgnoreLineAsync(conn, rc, id, req));
        });

        // ---- the bank's calls to the sangha. The live connector adds the bank's encryption and its IP addresses;
        // until then the calls carry the shared secret from the settings (X-Bank-Secret).
        api.MapPost("/bank/hooks/{sangha}/validate", async (string sangha, BankValidateHook req, HttpContext http, Db db, ILogger<BankRunner> log) =>
        {
            await using var conn = await db.OpenTenantAsync(sangha, http.RequestAborted);
            if (!await BankService.HookAllowedAsync(conn, http.Request.Headers["X-Bank-Secret"]))
            {
                log.LogWarning("Bank validation call for {Sangha} refused: wrong or missing secret, or the connection is off", sangha);
                return Results.Unauthorized();
            }
            var r = await BankService.ValidateAsync(conn, req.Van, req.Amount);
            log.LogInformation("Bank asked {Sangha} about {Van} for {Amount}: {Answer} {Reason}", sangha, req.Van, req.Amount, r.Valid ? "accept" : "reject", r.Reason);
            return Results.Ok(new { valid = r.Valid, reason = r.Reason });
        }).AllowAnonymous();

        api.MapPost("/bank/hooks/{sangha}/credit", async (string sangha, InwardNotice req, HttpContext http, Db db, ILogger<BankRunner> log) =>
        {
            await using var conn = await db.OpenTenantAsync(sangha, http.RequestAborted);
            if (!await BankService.HookAllowedAsync(conn, http.Request.Headers["X-Bank-Secret"]))
            {
                log.LogWarning("Bank credit call for {Sangha} refused: wrong or missing secret, or the connection is off", sangha);
                return Results.Unauthorized();
            }
            var credit = await BankService.CreditAsync(conn, req);
            if (credit.Status == "UNMATCHED")
                log.LogWarning("Bank credit {Utr} for {Sangha} to unknown number {Van} ({Amount}) is held for the manager to place", credit.Utr, sangha, credit.Van, credit.Amount);
            else
                log.LogInformation("Bank credit {Utr} for {Sangha}: {Amount} to {Van}, {Status}", credit.Utr, sangha, credit.Amount, credit.Van, credit.Status);
            return Results.Ok(new { id = credit.Id, status = credit.Status });
        }).AllowAnonymous();
    }
}

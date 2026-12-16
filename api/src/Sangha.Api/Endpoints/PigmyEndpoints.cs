using Sangha.Api.Infrastructure;
using Sangha.Core.Deposits;

namespace Sangha.Api.Endpoints;

public sealed record PgMonthRequest(DateOnly Month);

public static class PigmyEndpoints
{
    public static void MapPigmy(this RouteGroupBuilder secured)
    {
        secured.MapGet("/pigmy/schemes", async (ApiContext api) => Results.Ok(await PigmyService.SchemesAsync(await api.ConnectionAsync())));
        secured.MapPost("/pigmy/schemes", async (PgScheme s, ApiContext api) =>
        {
            var (conn, ctx) = await api.ForBranchAsync();
            return Results.Ok(await PigmyService.SaveSchemeAsync(conn, ctx, null, s));
        });
        secured.MapPut("/pigmy/schemes/{code}", async (string code, PgScheme s, ApiContext api) =>
        {
            var (conn, ctx) = await api.ForBranchAsync();
            return Results.Ok(await PigmyService.SaveSchemeAsync(conn, ctx, code, s));
        });

        secured.MapGet("/pigmy/agents", async (ApiContext api) =>
        {
            var (conn, ctx) = await api.ForBranchAsync();
            return Results.Ok(await PigmyService.AgentsAsync(conn, ctx));
        });
        secured.MapGet("/pigmy/agents/candidates", async (ApiContext api) =>
        {
            var (conn, ctx) = await api.ForBranchAsync();
            return Results.Ok(await PigmyService.CandidatesAsync(conn, ctx));
        });
        secured.MapPost("/pigmy/agents", async (PgAgentInput req, ApiContext api) =>
        {
            var (conn, ctx) = await api.ForBranchAsync();
            return Results.Ok(await PigmyService.SaveAgentAsync(conn, ctx, null, req));
        });
        secured.MapPut("/pigmy/agents/{id:int}", async (int id, PgAgentInput req, ApiContext api) =>
        {
            var (conn, ctx) = await api.ForBranchAsync();
            return Results.Ok(await PigmyService.SaveAgentAsync(conn, ctx, id, req));
        });
        secured.MapPost("/pigmy/agents/{id:int}/handover", async (int id, PgHandoverInput req, ApiContext api) =>
        {
            var (conn, ctx) = await api.ForBranchAsync();
            return Results.Ok(await PigmyService.HandoverAsync(conn, ctx, id, req));
        });
        secured.MapGet("/pigmy/agents/{id:int}/day", async (int id, DateOnly date, ApiContext api) =>
        {
            var (conn, ctx) = await api.ForBranchAsync();
            return Results.Ok(await PigmyService.DaySheetAsync(conn, ctx, id, date));
        });

        secured.MapPost("/pigmy/agents/{id:int}/move", async (int id, PgMoveInput req, ApiContext api) =>
        {
            var (conn, ctx) = await api.ForBranchAsync();
            return Results.Ok(await PigmyService.MoveAccountsAsync(conn, ctx, id, req));
        });
        secured.MapGet("/reports/pigmy-collections", async (DateOnly from, DateOnly to, bool? allBranches, ApiContext api) =>
        {
            var (conn, ctx) = await api.ForBranchAsync();
            return Results.Ok(await PigmyService.SummaryAsync(conn, ctx, from, to, allBranches ?? false));
        });

        // The signed-in agent's own list, or (for staff) any agent's
        secured.MapGet("/pigmy/route", async (int? agentId, ApiContext api) =>
        {
            var (conn, ctx) = await api.ForBranchAsync();
            return Results.Ok(await PigmyService.RouteAsync(conn, ctx, agentId));
        });
        secured.MapPost("/pigmy/collect", async (PgCollectInput req, ApiContext api) =>
        {
            var (conn, ctx) = await api.ForBranchAsync();
            return Results.Ok(await PigmyService.CollectAsync(conn, ctx, req));
        });
        secured.MapPost("/pigmy/sheet", async (PgSheetInput req, ApiContext api) =>
        {
            var (conn, ctx) = await api.ForBranchAsync();
            return Results.Ok(await PigmyService.SheetAsync(conn, ctx, req));
        });

        secured.MapGet("/pigmy/commission", async (DateOnly month, ApiContext api) =>
        {
            var (conn, ctx) = await api.ForBranchAsync();
            return Results.Ok(await PigmyService.CommissionAsync(conn, ctx, month));
        });
        secured.MapPost("/pigmy/commission", async (PgMonthRequest req, ApiContext api) =>
        {
            var (conn, ctx) = await api.ForBranchAsync();
            return Results.Ok(await PigmyService.PostCommissionAsync(conn, ctx, req.Month));
        });
        secured.MapPost("/pigmy/commission/{id:long}/pay", async (long id, PgCommissionPayInput req, ApiContext api) =>
        {
            var (conn, ctx) = await api.ForBranchAsync();
            return Results.Ok(await PigmyService.PayCommissionAsync(conn, ctx, id, req));
        });

        secured.MapGet("/pigmy", async (string? view, string? q, int? agentId, ApiContext api) =>
        {
            var (conn, ctx) = await api.ForBranchAsync();
            return Results.Ok(await PigmyService.ListAsync(conn, ctx, new PgListQuery(view, q, agentId)));
        });
        secured.MapPost("/pigmy", async (PgOpenInput req, ApiContext api) =>
        {
            var (conn, ctx) = await api.ForBranchAsync();
            return Results.Ok(await PigmyService.OpenAsync(conn, ctx, req));
        });
        secured.MapGet("/pigmy/{accountNo}", async (string accountNo, ApiContext api) =>
        {
            var (conn, ctx) = await api.ForBranchAsync();
            return Results.Ok(await PigmyService.GetAsync(conn, ctx, accountNo));
        });
        secured.MapPost("/pigmy/{accountNo}/close", async (string accountNo, PgCloseInput req, ApiContext api) =>
        {
            var (conn, ctx) = await api.ForBranchAsync();
            return Results.Ok(await PigmyService.CloseAsync(conn, ctx, accountNo, req));
        });
    }
}

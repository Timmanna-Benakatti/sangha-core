using Sangha.Api.Infrastructure;
using Sangha.Core.Accounts;

namespace Sangha.Api.Endpoints;

public static class ChequeEndpoints
{
    public static void MapCheques(this RouteGroupBuilder secured)
    {
        secured.MapGet("/cheques/banks", async (ApiContext api) =>
        {
            var (conn, ctx) = await api.ForBranchAsync();
            return Results.Ok(await ChequeService.BanksAsync(conn, ctx));
        });
        secured.MapGet("/cheques", async (string? status, string? q, long? memberId, ApiContext api) =>
        {
            var (conn, ctx) = await api.ForBranchAsync();
            return Results.Ok(await ChequeService.ListAsync(conn, ctx, status, q, memberId));
        });
        secured.MapGet("/cheques/{id:long}", async (long id, ApiContext api) =>
        {
            var (conn, ctx) = await api.ForBranchAsync();
            return Results.Ok(await ChequeService.GetAsync(conn, ctx, id));
        });
        secured.MapPost("/cheques", async (ChequeReceiveInput req, ApiContext api) =>
        {
            var (conn, ctx) = await api.ForBranchAsync();
            return Results.Ok(await ChequeService.ReceiveAsync(conn, ctx, req));
        });
        secured.MapPost("/cheques/{id:long}/deposit", async (long id, ChequeDepositInput req, ApiContext api) =>
        {
            var (conn, ctx) = await api.ForBranchAsync();
            return Results.Ok(await ChequeService.DepositAsync(conn, ctx, id, req));
        });
        secured.MapPost("/cheques/{id:long}/clear", async (long id, ChequeClearInput req, ApiContext api) =>
        {
            var (conn, ctx) = await api.ForBranchAsync();
            return Results.Ok(await ChequeService.ClearAsync(conn, ctx, id, req));
        });
        secured.MapPost("/cheques/{id:long}/bounce", async (long id, ChequeBounceInput req, ApiContext api) =>
        {
            var (conn, ctx) = await api.ForBranchAsync();
            return Results.Ok(await ChequeService.BounceAsync(conn, ctx, id, req));
        });
        secured.MapPost("/cheques/{id:long}/return", async (long id, ChequeReturnInput req, ApiContext api) =>
        {
            var (conn, ctx) = await api.ForBranchAsync();
            return Results.Ok(await ChequeService.ReturnAsync(conn, ctx, id, req));
        });
    }
}

using Sangha.Api.Infrastructure;
using Sangha.Api.Sms;
using Sangha.Core.Common;
using Sangha.Core.Sms;

namespace Sangha.Api.Endpoints;

public static class SmsEndpoints
{
    public static void MapSms(this RouteGroupBuilder secured)
    {
        secured.MapGet("/sms/settings", async (ApiContext api) =>
        {
            var (conn, ctx) = await api.ForBranchAsync();
            return Results.Ok(await SmsService.SettingsAsync(conn, ctx));
        });
        secured.MapPut("/sms/settings", async (SmsSettingsInput req, ApiContext api) =>
        {
            var (conn, ctx) = await api.ForBranchAsync();
            return Results.Ok(await SmsService.SaveSettingsAsync(conn, ctx, req));
        });
        secured.MapGet("/sms/templates", async (ApiContext api) =>
        {
            var (conn, ctx) = await api.ForBranchAsync();
            return Results.Ok(await SmsService.TemplatesAsync(conn, ctx));
        });
        secured.MapPut("/sms/templates/{code}/{lang}", async (string code, string lang, SmsTemplateInput req, ApiContext api) =>
        {
            var (conn, ctx) = await api.ForBranchAsync();
            return Results.Ok(await SmsService.SaveTemplateAsync(conn, ctx, code, lang, req));
        });
        secured.MapPost("/sms/test", async (SmsTestInput req, ApiContext api, SmsRunner runner, CancellationToken ct) =>
        {
            var (conn, ctx) = await api.ForBranchAsync();
            var m = await SmsService.TestAsync(conn, ctx, req);
            if (m.Status == "QUEUED") await runner.RunAsync(ctx.SanghaCode, false, ct);
            return Results.Ok(m);
        });
        // Runs the outbox now: new messages, today's reminders (even before the set time), and sending
        secured.MapPost("/sms/run", async (ApiContext api, SmsRunner runner, CancellationToken ct) =>
        {
            var (_, ctx) = await api.ForBranchAsync();
            ctx.Require("settings.edit");
            return Results.Ok(await runner.RunAsync(ctx.SanghaCode, true, ct));
        });
        secured.MapGet("/sms/messages", async (DateOnly from, DateOnly to, string? status, string? q, bool? allBranches, ApiContext api) =>
        {
            var (conn, ctx) = await api.ForBranchAsync();
            return Results.Ok(await SmsService.MessagesAsync(conn, ctx, from, to, status, q, allBranches ?? false));
        });
        secured.MapPost("/sms/messages/{id:long}/retry", async (long id, ApiContext api) =>
        {
            var (conn, ctx) = await api.ForBranchAsync();
            return Results.Ok(await SmsService.RetryAsync(conn, ctx, id));
        });
        secured.MapGet("/members/{id:long}/sms", async (long id, ApiContext api) =>
        {
            var (conn, ctx) = await api.ForBranchAsync();
            return Results.Ok(await SmsService.MemberAsync(conn, ctx, id));
        });
        secured.MapPut("/members/{id:long}/sms", async (long id, SmsMemberPrefsInput req, ApiContext api) =>
        {
            var (conn, ctx) = await api.ForBranchAsync();
            return Results.Ok(await SmsService.SaveMemberAsync(conn, ctx, id, req));
        });
    }
}

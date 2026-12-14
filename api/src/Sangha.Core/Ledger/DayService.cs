using Dapper;
using Npgsql;
using Sangha.Core.Common;
using Sangha.Core.Data;

namespace Sangha.Core.Ledger;

public sealed record BusinessDay(DateOnly BusinessDate, string State);

public static class DayService
{
    /// <summary>The open day, or else the most recent closed one; null for a branch that has never opened.</summary>
    public static Task<BusinessDay?> CurrentAsync(NpgsqlConnection conn, short branchId) =>
        conn.QuerySingleOrDefaultAsync<BusinessDay>(
            """
            SELECT business_date AS "BusinessDate", state AS "State" FROM business_day
             WHERE branch_id = @branchId
             ORDER BY (state = 'OPEN') DESC, business_date DESC
             LIMIT 1
            """, new { branchId });

    public static async Task<BusinessDay> OpenAsync(NpgsqlConnection conn, RequestContext ctx, DateOnly date)
    {
        ctx.Require("day.open");
        return await conn.InTransactionAsync(async tx =>
        {
            await conn.ExecuteAsync("SELECT open_day(@branchId, @date, @userId)", new { branchId = ctx.BranchId, date, userId = ctx.UserId }, tx);
            await Audit.WriteAsync(conn, tx, ctx, "DAY_OPEN", "business_day", date.ToString("yyyy-MM-dd"));
            return new BusinessDay(date, "OPEN");
        });
    }

    public static async Task<BusinessDay> CloseAsync(NpgsqlConnection conn, RequestContext ctx)
    {
        ctx.Require("day.close");
        return await conn.InTransactionAsync(async tx =>
        {
            var date = await LedgerService.OpenDayAsync(conn, tx, ctx.BranchId);
            await conn.ExecuteAsync("SELECT close_day(@branchId, @date, @userId)", new { branchId = ctx.BranchId, date, userId = ctx.UserId }, tx);
            await Audit.WriteAsync(conn, tx, ctx, "DAY_CLOSE", "business_day", date.ToString("yyyy-MM-dd"));
            return new BusinessDay(date, "CLOSED");
        });
    }
}

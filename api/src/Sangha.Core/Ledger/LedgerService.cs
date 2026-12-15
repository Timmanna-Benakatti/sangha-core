using System.Text.Json;
using Dapper;
using Npgsql;
using Sangha.Core.Common;

namespace Sangha.Core.Ledger;

/// <summary>One side of a voucher. Control ledgers need AccountNo; plain ledgers must not have one.</summary>
public sealed record PostingLine(string Gl, decimal? Debit = null, decimal? Credit = null, string? AccountNo = null)
{
    public static PostingLine Dr(string gl, decimal amount, string? accountNo = null) => new(gl, amount, null, accountNo);
    public static PostingLine Cr(string gl, decimal amount, string? accountNo = null) => new(gl, null, amount, accountNo);
}

/// <summary>A posted voucher. Replayed: the idempotency key was seen before, so nothing new was posted.</summary>
public sealed record PostedVoucher(long Id, string VoucherNo, bool Replayed = false);

public static class VoucherTypes
{
    public const string Receipt = "RECEIPT";
    public const string Payment = "PAYMENT";
    public const string Transfer = "TRANSFER";
    public const string Contra = "CONTRA";
}

/// <summary>
/// The only way money moves. Wraps the database's post_voucher function, which
/// checks balance, branch, open day, control ledgers and idempotency.
/// </summary>
public static class LedgerService
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull
    };

    public static async Task<PostedVoucher> PostAsync(
        NpgsqlConnection conn, NpgsqlTransaction tx,
        short branchId, DateOnly businessDate, string voucherType, string eventCode, string? narration,
        string idempotencyKey, long makerId, IReadOnlyList<PostingLine> lines, long? checkerId = null)
    {
        foreach (var line in lines)
        {
            var amount = line.Debit ?? line.Credit ?? 0;
            if (amount <= 0 || decimal.Round(amount, 2) != amount)
            {
                throw new DomainException("INVALID_AMOUNT", "Amounts must be positive with at most two decimals");
            }
        }

        var payload = JsonSerializer.Serialize(lines.Select(l => new
        {
            gl = l.Gl,
            account_no = l.AccountNo,
            debit = l.Debit,
            credit = l.Credit
        }), Json);

        var replayed = await conn.ExecuteScalarAsync<bool>(
            "SELECT EXISTS (SELECT 1 FROM voucher WHERE idempotency_key = @idempotencyKey)", new { idempotencyKey }, tx);
        var id = await conn.ExecuteScalarAsync<long>(
            "SELECT post_voucher(@branchId, @businessDate, @voucherType, @eventCode, @narration, @idempotencyKey, @makerId, @lines::jsonb, NULL, @checkerId)",
            new { branchId, businessDate, voucherType, eventCode, narration, idempotencyKey, makerId, lines = payload, checkerId }, tx);
        var no = await conn.ExecuteScalarAsync<string>("SELECT voucher_no FROM voucher WHERE id = @id", new { id }, tx);
        return new PostedVoucher(id, no!, replayed);
    }

    public static async Task<PostedVoucher> ReverseAsync(
        NpgsqlConnection conn, NpgsqlTransaction tx, long voucherId, DateOnly businessDate, long makerId, string reason)
    {
        var id = await conn.ExecuteScalarAsync<long>(
            "SELECT reverse_voucher(@voucherId, @businessDate, @makerId, @reason)",
            new { voucherId, businessDate, makerId, reason }, tx);
        var no = await conn.ExecuteScalarAsync<string>("SELECT voucher_no FROM voucher WHERE id = @id", new { id }, tx);
        return new PostedVoucher(id, no!);
    }

    /// <summary>The branch's open business date, or an error if the day is not open.</summary>
    public static async Task<DateOnly> OpenDayAsync(NpgsqlConnection conn, NpgsqlTransaction? tx, short branchId)
    {
        var date = await conn.QuerySingleOrDefaultAsync<DateOnly?>(
            "SELECT business_date FROM business_day WHERE branch_id = @branchId AND state = 'OPEN'", new { branchId }, tx);
        return date ?? throw DomainException.Conflict("DAY_NOT_OPEN", "The business day is not open at this branch");
    }

    /// <summary>The acting user's cash drawer at the branch.</summary>
    public static async Task<string> DrawerAsync(NpgsqlConnection conn, NpgsqlTransaction? tx, long userId, short branchId)
    {
        var acct = await conn.QuerySingleOrDefaultAsync<string>(
            "SELECT account_no FROM sub_account WHERE owner_type = 'TELLER' AND user_id = @userId AND branch_id = @branchId AND status = 'ACTIVE'",
            new { userId, branchId }, tx);
        return acct ?? throw new DomainException("NO_CASH_DRAWER", "You have no cash drawer at this branch; ask the manager to assign one", 403);
    }
}

public static class Audit
{
    public static Task WriteAsync(NpgsqlConnection conn, NpgsqlTransaction? tx, RequestContext ctx,
        string action, string? entity = null, string? entityId = null, object? details = null) =>
        WriteAsync(conn, tx, ctx.UserId, ctx.BranchId, action, entity, entityId, details);

    public static Task WriteAsync(NpgsqlConnection conn, NpgsqlTransaction? tx, long? userId, short? branchId,
        string action, string? entity = null, string? entityId = null, object? details = null) =>
        conn.ExecuteAsync(
            "INSERT INTO audit_log (user_id, branch_id, action, entity, entity_id, details) VALUES (@userId, @branchId, @action, @entity, @entityId, @details::jsonb)",
            new { userId, branchId, action, entity, entityId, details = details is null ? null : JsonSerializer.Serialize(details) }, tx);
}

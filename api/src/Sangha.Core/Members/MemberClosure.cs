using System.Text.Json;
using Dapper;
using Npgsql;
using Sangha.Core.Common;
using Sangha.Core.Data;
using Sangha.Core.Ledger;

namespace Sangha.Core.Members;

// Closing a membership, on the member's signed closure application:
// share money and any savings balance are paid back; admission fee and funds are not.
// The clerk sends the closure for approval; a manager approves; payout, account closing and
// the member's status change happen together in one transaction.

public sealed record ClosureLine(string AccountNo, string ProductKind, string NameEn, string NameKn, decimal Balance);
public sealed record ClosureKept(string NameEn, string NameKn, decimal Amount);
public sealed record ClosureBlocker(string Code, string Message);

public sealed record ClosurePreview(long MemberId, string MemberNo, string NameEn, string? NameKn, string Status,
    IReadOnlyList<ClosureLine> Refund, decimal Total, IReadOnlyList<ClosureKept> NotRefunded,
    IReadOnlyList<ClosureBlocker> Blockers, long? PendingRequestId, DateOnly? ClosedOn, string? ClosureReason,
    DateOnly? ApplicationOn, long? PayoutVoucherId);

public sealed record CloseMembership(DateOnly ApplicationDate, string Reason, bool FormReceived, string IdempotencyKey);

public sealed record ClosureRequested(long RequestId, decimal Total);

public static partial class MemberService
{
    private static readonly string[] RefundableKinds = ["SHARE", "SAVINGS"];

    public static async Task<ClosurePreview> ClosurePreviewAsync(NpgsqlConnection conn, RequestContext ctx, long memberId)
    {
        ctx.Require("member.view");
        return await PreviewAsync(conn, null, ctx, memberId, ignoreRequestId: null);
    }

    public static async Task<ClosureRequested> RequestClosureAsync(NpgsqlConnection conn, RequestContext ctx, long memberId, CloseMembership req)
    {
        ctx.Require("txn.post");
        var errors = new List<string>();
        if (!req.FormReceived) errors.Add("the signed closure application must be received first");
        if (string.IsNullOrWhiteSpace(req.Reason) || req.Reason.Trim().Length < 3) errors.Add("give the reason for closing");
        if (string.IsNullOrWhiteSpace(req.IdempotencyKey) || req.IdempotencyKey.Length < 8) errors.Add("idempotency key is required");
        if (errors.Count > 0) throw new DomainException("VALIDATION", string.Join("; ", errors));

        return await conn.InTransactionAsync(async tx =>
        {
            var existing = await conn.QuerySingleOrDefaultAsync<(long Id, decimal Amount)?>(
                "SELECT id, amount FROM txn_request WHERE kind = 'MEMBER_CLOSURE' AND payload->>'idempotencyKey' = @key",
                new { key = req.IdempotencyKey }, tx);
            if (existing is { } e) return new ClosureRequested(e.Id, e.Amount);

            await conn.ExecuteAsync("SELECT 1 FROM member WHERE id = @memberId FOR UPDATE", new { memberId }, tx);
            var p = await PreviewAsync(conn, tx, ctx, memberId, ignoreRequestId: null);
            if (p.Blockers.Count > 0) throw DomainException.Conflict(p.Blockers[0].Code, string.Join("; ", p.Blockers.Select(b => b.Message)));

            var day = await LedgerService.OpenDayAsync(conn, tx, ctx.BranchId);
            var joined = await conn.ExecuteScalarAsync<DateOnly>("SELECT joined_on FROM member WHERE id = @memberId", new { memberId }, tx);
            if (req.ApplicationDate > day || req.ApplicationDate < joined)
                throw new DomainException("VALIDATION", "the application date must be between joining and today");
            var drawer = await LedgerService.DrawerAsync(conn, tx, ctx.UserId, ctx.BranchId);
            if (p.Total <= 0) throw new DomainException("NOTHING_TO_REFUND", "There is nothing to refund");

            var summary = string.Join(" + ", p.Refund.Where(l => l.Balance > 0).Select(l => $"{l.NameEn} {l.Balance:0.00}"));
            var requestId = await conn.ExecuteScalarAsync<long>(
                """
                INSERT INTO txn_request (branch_id, kind, payload, amount, reason, maker_id)
                VALUES (@branchId, 'MEMBER_CLOSURE', @payload::jsonb, @amount, @reason, @makerId)
                RETURNING id
                """,
                new
                {
                    branchId = ctx.BranchId,
                    payload = JsonSerializer.Serialize(new
                    {
                        memberId, accountNo = p.Refund.First(l => l.ProductKind == "SHARE").AccountNo, drawer,
                        lines = p.Refund.Select(l => new { l.AccountNo, l.Balance }),
                        applicationDate = req.ApplicationDate.ToString("yyyy-MM-dd"), reason = req.Reason.Trim(),
                        idempotencyKey = req.IdempotencyKey
                    }),
                    amount = p.Total,
                    reason = $"Close membership {p.MemberNo}: {summary}. {req.Reason.Trim()}",
                    makerId = ctx.UserId
                }, tx);
            await Audit.WriteAsync(conn, tx, ctx, "CLOSURE_REQUESTED", "member", memberId.ToString(),
                new { requestId, Amount = p.Total, reason = req.Reason.Trim(), applicationDate = req.ApplicationDate });
            return new ClosureRequested(requestId, p.Total);
        });
    }

    /// <summary>Called by the approval flow when a manager approves a MEMBER_CLOSURE request. Runs inside its transaction.</summary>
    public static async Task<PostedVoucher> ApproveClosureAsync(NpgsqlConnection conn, NpgsqlTransaction tx, RequestContext ctx,
        long requestId, string payload, long makerId)
    {
        using var doc = JsonDocument.Parse(payload);
        var root = doc.RootElement;
        var memberId = root.GetProperty("memberId").GetInt64();
        var drawer = root.GetProperty("drawer").GetString()!;
        var key = root.GetProperty("idempotencyKey").GetString()!;
        var reason = root.GetProperty("reason").GetString()!;
        var applicationDate = DateOnly.Parse(root.GetProperty("applicationDate").GetString()!);
        var requested = root.GetProperty("lines").EnumerateArray()
            .ToDictionary(l => l.GetProperty("AccountNo").GetString()!, l => l.GetProperty("Balance").GetDecimal());

        await conn.ExecuteAsync("SELECT 1 FROM member WHERE id = @memberId FOR UPDATE", new { memberId }, tx);
        await conn.ExecuteAsync("SELECT 1 FROM sub_account WHERE member_id = @memberId FOR UPDATE", new { memberId }, tx);
        var p = await PreviewAsync(conn, tx, ctx, memberId, ignoreRequestId: requestId);
        if (p.Blockers.Count > 0) throw DomainException.Conflict(p.Blockers[0].Code, string.Join("; ", p.Blockers.Select(b => b.Message)));

        // Money moved since the clerk sent it (a deposit, say): the clerk must send it again with the new amounts
        var now = p.Refund.ToDictionary(l => l.AccountNo, l => l.Balance);
        if (now.Count != requested.Count || now.Any(kv => !requested.TryGetValue(kv.Key, out var v) || v != kv.Value))
            throw DomainException.Conflict("BALANCES_CHANGED", "The balances changed after this closure was sent. Reject it and send it again.");

        var day = await LedgerService.OpenDayAsync(conn, tx, ctx.BranchId);
        var controls = (await conn.QueryAsync<(string AccountNo, string Gl)>(
            "SELECT account_no, control_gl_code FROM sub_account WHERE member_id = @memberId", new { memberId }, tx)).ToDictionary(x => x.AccountNo, x => x.Gl);
        var lines = p.Refund.Where(l => l.Balance > 0).Select(l => PostingLine.Dr(controls[l.AccountNo], l.Balance, l.AccountNo)).ToList();
        lines.Add(PostingLine.Cr("3102", p.Total, drawer));
        var voucher = await LedgerService.PostAsync(conn, tx, ctx.BranchId, day, VoucherTypes.Payment, "MEMBER_CLOSURE",
            $"Membership closure: {p.MemberNo} {p.NameEn}. {reason}", key, makerId, lines, checkerId: ctx.UserId);

        await conn.ExecuteAsync(
            "UPDATE sub_account SET status = 'CLOSED', closed_on = @day WHERE member_id = @memberId AND status <> 'CLOSED'", new { day, memberId }, tx);
        await conn.ExecuteAsync(
            """
            UPDATE member SET status = 'CLOSED', closed_on = @day, closure_reason = @reason, closure_application_on = @applicationDate,
                   version = version + 1, updated_at = now(), updated_by = @userId
             WHERE id = @memberId
            """, new { day, reason, applicationDate, userId = ctx.UserId, memberId }, tx);
        await Audit.WriteAsync(conn, tx, ctx, "MEMBER_CLOSED", "member", memberId.ToString(),
            new { voucher.VoucherNo, Amount = p.Total, reason, requestId });
        return voucher;
    }

    private static async Task<ClosurePreview> PreviewAsync(NpgsqlConnection conn, NpgsqlTransaction? tx, RequestContext ctx, long memberId, long? ignoreRequestId)
    {
        var m = await conn.QuerySingleOrDefaultAsync<(long Id, string MemberNo, string NameEn, string? NameKn, string Status, short BranchId,
            DateOnly? ClosedOn, string? ClosureReason, DateOnly? ApplicationOn)?>(
            """
            SELECT id, member_no, name_en, name_kn, status, home_branch_id, closed_on, closure_reason, closure_application_on
              FROM member WHERE id = @memberId
            """, new { memberId }, tx) ?? throw new DomainException("MEMBER_NOT_FOUND", "Member not found", 404);

        var accounts = (await conn.QueryAsync<(string AccountNo, string Kind, string NameEn, string NameKn, string Status, short BranchId, decimal Balance)>(
            """
            SELECT s.account_no, p.kind, p.name_en, p.name_kn, s.status, s.branch_id, coalesce(ab.balance, 0)
              FROM sub_account s
              JOIN product p ON p.id = s.product_id
              LEFT JOIN account_balance ab ON ab.sub_account_id = s.id
             WHERE s.member_id = @memberId
             ORDER BY CASE p.kind WHEN 'SHARE' THEN 1 WHEN 'SAVINGS' THEN 2 ELSE 3 END, s.account_no
            """, new { memberId }, tx)).ToList();

        var refund = accounts.Where(a => RefundableKinds.Contains(a.Kind) && a.Status != "CLOSED")
            .Select(a => new ClosureLine(a.AccountNo, a.Kind, a.NameEn, a.NameKn, a.Balance)).ToList();

        // What was paid at admission and stays with the sangha
        var kept = (await conn.QueryAsync<ClosureKept>(
            """
            SELECT coalesce(ac.name_en, g.name_en) AS "NameEn", coalesce(ac.name_kn, g.name_kn) AS "NameKn", vl.credit AS "Amount"
              FROM voucher v
              JOIN voucher_line vl ON vl.voucher_id = v.id AND vl.sub_account_id IS NULL AND vl.credit > 0
              JOIN gl_account g ON g.code = vl.gl_code
              LEFT JOIN admission_charge ac ON ac.gl_code = vl.gl_code
             WHERE v.event_code = 'MEMBER_ADMISSION'
               AND v.id = (SELECT min(v2.id) FROM voucher v2 JOIN voucher_line l2 ON l2.voucher_id = v2.id
                             JOIN sub_account s2 ON s2.id = l2.sub_account_id
                            WHERE s2.member_id = @memberId AND v2.event_code = 'MEMBER_ADMISSION')
             ORDER BY vl.line_no
            """, new { memberId }, tx)).ToList();

        var pending = await conn.QuerySingleOrDefaultAsync<long?>(
            """
            SELECT id FROM txn_request
             WHERE status = 'PENDING' AND kind = 'MEMBER_CLOSURE' AND (payload->>'memberId')::bigint = @memberId
               AND (@ignore::bigint IS NULL OR id <> @ignore::bigint)
             LIMIT 1
            """, new { memberId, ignore = ignoreRequestId }, tx);
        var otherPending = await conn.ExecuteScalarAsync<bool>(
            """
            SELECT EXISTS (SELECT 1 FROM txn_request r JOIN sub_account s ON s.account_no = r.payload->>'accountNo'
                            WHERE r.status = 'PENDING' AND r.kind <> 'MEMBER_CLOSURE' AND s.member_id = @memberId)
            """, new { memberId }, tx);
        var payout = await conn.QuerySingleOrDefaultAsync<long?>(
            """
            SELECT min(v.id) FROM voucher v JOIN voucher_line vl ON vl.voucher_id = v.id JOIN sub_account s ON s.id = vl.sub_account_id
             WHERE s.member_id = @memberId AND v.event_code = 'MEMBER_CLOSURE'
            """, new { memberId }, tx);

        var blockers = new List<ClosureBlocker>();
        if (m.Status != "ACTIVE") blockers.Add(new("MEMBER_NOT_ACTIVE", $"The member is already {m.Status.ToLowerInvariant()}"));
        else
        {
            if (m.BranchId != ctx.BranchId) blockers.Add(new("OTHER_BRANCH_MEMBER", "Close the membership at the member's home branch"));
            if (pending is not null) blockers.Add(new("CLOSURE_PENDING", "A closure for this member is already waiting for approval"));
            if (otherPending) blockers.Add(new("PENDING_APPROVALS", "A withdrawal for this member is waiting for approval; decide it first"));
            foreach (var a in accounts.Where(a => !RefundableKinds.Contains(a.Kind) && a.Status != "CLOSED" && a.Balance != 0))
                blockers.Add(new("OPEN_ACCOUNTS", $"{a.NameEn} {a.AccountNo} still has {a.Balance:0.00}; settle it first"));
            foreach (var a in accounts.Where(a => a.Status == "FROZEN"))
                blockers.Add(new("ACCOUNT_FROZEN", $"{a.AccountNo} is frozen"));
            if (refund.All(r => r.ProductKind != "SHARE")) blockers.Add(new("NO_SHARE_ACCOUNT", "The member has no open share account"));
        }

        return new ClosurePreview(m.Id, m.MemberNo, m.NameEn, m.NameKn, m.Status, refund, refund.Sum(r => r.Balance), kept, blockers,
            pending, m.ClosedOn, m.ClosureReason, m.ApplicationOn, payout);
    }
}

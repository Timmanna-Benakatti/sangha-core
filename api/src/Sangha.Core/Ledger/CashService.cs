using System.Text.Json;
using Dapper;
using Npgsql;
using Sangha.Core.Common;
using Sangha.Core.Data;

namespace Sangha.Core.Ledger;

public sealed record CashCount(IReadOnlyDictionary<string, int> Denominations, decimal LooseAmount, string? Remarks);
public sealed record CashIssueInput(string DrawerAccountNo, decimal Amount, string? Note, string IdempotencyKey);
public sealed record CashDecision(string? Note);

public sealed record CashHandover(long Id, DateOnly BusinessDate, string DrawerAccountNo, long CashierId, string CashierName,
    IReadOnlyDictionary<string, int> Denominations, decimal LooseAmount, decimal Counted, decimal BookBalance, decimal Difference,
    string? Remarks, string Status, DateTime SubmittedAt, string? DecidedBy, DateTime? DecidedAt, string? DecisionNote,
    long? VoucherId, string? VoucherNo, decimal? BookNow);

public sealed record DrawerPosition(string AccountNo, long UserId, string OwnerName, decimal Balance, CashHandover? Waiting,
    int HandedOverToday, decimal OpeningToday, decimal IssuedToday, decimal ReceivedToday, decimal PaidToday, decimal HandedToday);
public sealed record CashPosition(DateOnly? BusinessDate, bool DayOpen, decimal SafeBalance, decimal DrawersTotal, IReadOnlyList<DrawerPosition> Drawers,
    IReadOnlyList<CashHandover> Today, bool CanManage, string? MyDrawer, IReadOnlyList<string> Denominations);
public sealed record CashPosted(long VoucherId, string VoucherNo, decimal SafeBalance);

/// <summary>
/// Cash between the main safe and the cashiers' drawers: the morning issue, and the evening count
/// that hands a drawer back. A count is checked by the manager before the cash moves to the safe;
/// any shortage waits in suspense until it is recovered, any excess until it is explained.
/// </summary>
public static class CashService
{
    private const string SafeGl = "3101";
    private const string DrawerGl = "3102";
    private const string ShortGl = "3705";   // Suspense - debit
    private const string ExcessGl = "2408";  // Suspense - credit

    /// <summary>Notes (N) and coins (C) in use, largest first.</summary>
    public static readonly (string Key, decimal Value)[] Denominations =
    [
        ("N500", 500), ("N200", 200), ("N100", 100), ("N50", 50), ("N20", 20), ("N10", 10),
        ("C20", 20), ("C10", 10), ("C5", 5), ("C2", 2), ("C1", 1),
    ];

    public static decimal Total(IReadOnlyDictionary<string, int> counts, decimal loose) =>
        Denominations.Sum(d => d.Value * (counts.TryGetValue(d.Key, out var n) ? n : 0)) + loose;

    private static async Task<decimal> SafeBalanceAsync(NpgsqlConnection conn, NpgsqlTransaction? tx, short branchId) =>
        await conn.ExecuteScalarAsync<decimal>(
            """
            SELECT coalesce(sum(vl.debit - vl.credit), 0) FROM voucher_line vl JOIN voucher v ON v.id = vl.voucher_id
             WHERE vl.gl_code = '3101' AND v.branch_id = @b
            """, new { b = branchId }, tx);

    public static async Task<CashPosition> PositionAsync(NpgsqlConnection conn, RequestContext ctx)
    {
        ctx.Require("txn.post");
        var manage = ctx.Can("txn.approve");
        var day = await DayService.CurrentAsync(conn, ctx.BranchId);
        var date = day?.BusinessDate;
        var open = day?.State == "OPEN";
        var drawers = (await conn.QueryAsync<(long Id, string AccountNo, long UserId, string OwnerName, decimal Balance)>(
            """
            SELECT s.id, s.account_no, s.user_id, s.owner_name, coalesce(ab.balance, 0)
              FROM sub_account s LEFT JOIN account_balance ab ON ab.sub_account_id = s.id
             WHERE s.owner_type = 'TELLER' AND s.branch_id = @b AND s.status = 'ACTIVE' AND (@manage OR s.user_id = @u)
             ORDER BY (s.user_id = @u) DESC, s.owner_name
            """, new { b = ctx.BranchId, manage, u = ctx.UserId })).ToList();

        var today = date is null ? [] : await HandoversAsync(conn, ctx, date.Value, manage ? null : ctx.UserId);
        // Money through each drawer today, split by where it came from
        var flows = date is null ? [] : (await conn.QueryAsync<(string AccountNo, string Event, decimal In, decimal Out)>(
            """
            SELECT s.account_no, v.event_code, sum(vl.debit), sum(vl.credit)
              FROM voucher_line vl JOIN voucher v ON v.id = vl.voucher_id JOIN sub_account s ON s.id = vl.sub_account_id
             WHERE vl.gl_code = '3102' AND v.branch_id = @b AND v.business_date = @date
             GROUP BY s.account_no, v.event_code
            """, new { b = ctx.BranchId, date })).ToList();

        var list = drawers.Select(d =>
        {
            var mine = flows.Where(f => f.AccountNo == d.AccountNo).ToList();
            var issued = mine.Where(f => f.Event == "CASH_ISSUE").Sum(f => f.In - f.Out);
            var handed = mine.Where(f => f.Event == "CASH_HANDOVER").Sum(f => f.Out - f.In);
            var received = mine.Where(f => f.Event is not ("CASH_ISSUE" or "CASH_HANDOVER")).Sum(f => f.In);
            var paid = mine.Where(f => f.Event is not ("CASH_ISSUE" or "CASH_HANDOVER")).Sum(f => f.Out);
            // What the drawer held when the day began, worked back from today's movements
            var opening = d.Balance - issued - received + paid + handed;
            return new DrawerPosition(d.AccountNo, d.UserId, d.OwnerName, d.Balance,
                today.FirstOrDefault(h => h.DrawerAccountNo == d.AccountNo && h.Status == "SUBMITTED"),
                today.Count(h => h.DrawerAccountNo == d.AccountNo && h.Status == "ACCEPTED"),
                opening, issued, received, paid, handed);
        }).ToList();

        return new CashPosition(date, open, manage ? await SafeBalanceAsync(conn, null, ctx.BranchId) : 0, list.Sum(d => d.Balance), list, today,
            manage, drawers.FirstOrDefault(d => d.UserId == ctx.UserId).AccountNo, Denominations.Select(d => d.Key).ToList());
    }

    private sealed record HandoverRow(long Id, DateOnly BusinessDate, string DrawerAccountNo, long CashierId, string CashierName, string Denominations,
        decimal LooseAmount, decimal Counted, decimal BookBalance, decimal Difference, string? Remarks, string Status, DateTime SubmittedAt,
        string? DecidedBy, DateTime? DecidedAt, string? DecisionNote, long? VoucherId, string? VoucherNo, decimal? BookNow);

    private const string HandoverSql =
        """
        SELECT h.id AS "Id", h.business_date AS "BusinessDate", s.account_no AS "DrawerAccountNo", h.cashier_id AS "CashierId",
               coalesce(c.full_name, c.username) AS "CashierName", h.denominations::text AS "Denominations", h.loose_amount AS "LooseAmount",
               h.counted AS "Counted", h.book_balance AS "BookBalance", h.difference AS "Difference", h.remarks AS "Remarks", h.status AS "Status",
               h.submitted_at AS "SubmittedAt", coalesce(d.full_name, d.username) AS "DecidedBy", h.decided_at AS "DecidedAt",
               h.decision_note AS "DecisionNote", h.voucher_id AS "VoucherId", v.voucher_no AS "VoucherNo",
               CASE WHEN h.status = 'SUBMITTED' THEN coalesce(ab.balance, 0) END AS "BookNow"
          FROM cash_handover h
          JOIN sub_account s ON s.id = h.drawer_id
          JOIN app_user c ON c.id = h.cashier_id
          LEFT JOIN app_user d ON d.id = h.decided_by
          LEFT JOIN voucher v ON v.id = h.voucher_id
          LEFT JOIN account_balance ab ON ab.sub_account_id = s.id
        """;

    private static CashHandover Map(HandoverRow r) => new(r.Id, r.BusinessDate, r.DrawerAccountNo, r.CashierId, r.CashierName,
        JsonSerializer.Deserialize<Dictionary<string, int>>(r.Denominations) ?? [], r.LooseAmount, r.Counted, r.BookBalance, r.Difference,
        r.Remarks, r.Status, r.SubmittedAt, r.DecidedBy, r.DecidedAt, r.DecisionNote, r.VoucherId, r.VoucherNo, r.BookNow);

    public static async Task<IReadOnlyList<CashHandover>> HandoversAsync(NpgsqlConnection conn, RequestContext ctx, DateOnly date, long? cashierId)
    {
        ctx.Require("txn.post");
        if (!ctx.Can("txn.approve")) cashierId = ctx.UserId;
        var rows = await conn.QueryAsync<HandoverRow>(HandoverSql +
            " WHERE h.branch_id = @b AND h.business_date = @date AND (@cashier::bigint IS NULL OR h.cashier_id = @cashier::bigint) ORDER BY h.submitted_at DESC",
            new { b = ctx.BranchId, date, cashier = cashierId });
        return rows.Select(Map).ToList();
    }

    private static async Task<CashHandover> OneAsync(NpgsqlConnection conn, NpgsqlTransaction? tx, long id) =>
        Map(await conn.QuerySingleAsync<HandoverRow>(HandoverSql + " WHERE h.id = @id", new { id }, tx));

    /// <summary>The cashier counts the drawer and hands it over. The manager then accepts it or asks for a recount.</summary>
    public static async Task<CashHandover> SubmitAsync(NpgsqlConnection conn, RequestContext ctx, CashCount req)
    {
        ctx.Require("txn.post");
        var counts = new Dictionary<string, int>();
        foreach (var (key, n) in req.Denominations ?? new Dictionary<string, int>())
        {
            if (!Denominations.Any(d => d.Key == key)) throw new DomainException("VALIDATION", $"unknown note or coin {key}");
            if (n < 0 || n > 100_000) throw new DomainException("VALIDATION", "counts must be between 0 and 1,00,000");
            if (n > 0) counts[key] = n;
        }
        if (req.LooseAmount < 0 || req.LooseAmount != Math.Round(req.LooseAmount, 2) || req.LooseAmount >= 1000)
            throw new DomainException("VALIDATION", "loose coins must be under ₹1,000 with at most two decimals");
        var counted = Total(counts, req.LooseAmount);
        var remarks = string.IsNullOrWhiteSpace(req.Remarks) ? null : req.Remarks.Trim();

        return await conn.InTransactionAsync(async tx =>
        {
            var date = await LedgerService.OpenDayAsync(conn, tx, ctx.BranchId);
            var drawer = await conn.QuerySingleOrDefaultAsync<(long Id, string AccountNo, decimal Balance)?>(
                """
                SELECT s.id, s.account_no, coalesce(ab.balance, 0) FROM sub_account s LEFT JOIN account_balance ab ON ab.sub_account_id = s.id
                 WHERE s.owner_type = 'TELLER' AND s.user_id = @u AND s.branch_id = @b AND s.status = 'ACTIVE' FOR UPDATE OF s
                """, new { u = ctx.UserId, b = ctx.BranchId }, tx)
                ?? throw new DomainException("NO_DRAWER", "You have no cash drawer at this branch");
            var d = drawer;
            if (await conn.ExecuteScalarAsync<bool>("SELECT EXISTS (SELECT 1 FROM cash_handover WHERE drawer_id = @id AND status = 'SUBMITTED')", new { id = d.Id }, tx))
                throw DomainException.Conflict("HANDOVER_WAITING", "Your count is already with the manager");
            if (d.Balance == 0 && counted == 0) throw new DomainException("NOTHING_TO_HAND_OVER", "The drawer holds no cash");
            if (counted != d.Balance && remarks is null)
                throw new DomainException("REMARKS_REQUIRED", "The count does not match the books; write what happened");

            var id = await conn.ExecuteScalarAsync<long>(
                """
                INSERT INTO cash_handover (branch_id, business_date, drawer_id, cashier_id, denominations, loose_amount, counted, book_balance, remarks)
                VALUES (@b, @date, @drawer, @u, @counts::jsonb, @loose, @counted, @book, @remarks) RETURNING id
                """, new
                {
                    b = ctx.BranchId, date, drawer = d.Id, u = ctx.UserId, counts = JsonSerializer.Serialize(counts), loose = req.LooseAmount,
                    counted, book = d.Balance, remarks,
                }, tx);
            await Audit.WriteAsync(conn, tx, ctx, "CASH_COUNTED", "cash_handover", id.ToString(),
                new { drawer = d.AccountNo, counted, book = d.Balance, difference = counted - d.Balance });
            return await OneAsync(conn, tx, id);
        });
    }

    /// <summary>The manager takes the counted cash into the safe; any difference goes to suspense.</summary>
    public static async Task<CashHandover> AcceptAsync(NpgsqlConnection conn, RequestContext ctx, long id, CashDecision req)
    {
        ctx.Require("txn.approve");
        return await conn.InTransactionAsync(async tx =>
        {
            var date = await LedgerService.OpenDayAsync(conn, tx, ctx.BranchId);
            var h = await conn.QuerySingleOrDefaultAsync<(long Id, long DrawerId, string AccountNo, long CashierId, decimal Counted, decimal Book, string Status, DateOnly Date, string Name)?>(
                """
                SELECT h.id, h.drawer_id, s.account_no, h.cashier_id, h.counted, h.book_balance, h.status, h.business_date, s.owner_name
                  FROM cash_handover h JOIN sub_account s ON s.id = h.drawer_id
                 WHERE h.id = @id AND h.branch_id = @b FOR UPDATE OF h
                """, new { id, b = ctx.BranchId }, tx) ?? throw DomainException.NotFound("Cash count");
            var x = h;
            if (x.Status != "SUBMITTED") throw DomainException.Conflict("HANDOVER_DECIDED", "This count has already been decided");
            if (x.Date != date) throw DomainException.Conflict("HANDOVER_OLD_DAY", "This count is from another day; ask for a fresh count");
            var bookNow = await conn.ExecuteScalarAsync<decimal>("SELECT coalesce(balance, 0) FROM account_balance WHERE sub_account_id = @d", new { d = x.DrawerId }, tx);
            if (bookNow != x.Book)
                throw DomainException.Conflict("BALANCE_CHANGED", $"The drawer has moved since it was counted (now ₹{bookNow:0.00}); ask for a recount");

            var lines = new List<PostingLine>();
            if (x.Counted > 0) lines.Add(PostingLine.Dr(SafeGl, x.Counted));
            var diff = x.Counted - x.Book;
            if (diff < 0) lines.Add(PostingLine.Dr(ShortGl, -diff));
            if (diff > 0) lines.Add(PostingLine.Cr(ExcessGl, diff));
            if (x.Book > 0) lines.Add(PostingLine.Cr(DrawerGl, x.Book, x.AccountNo));
            var narration = diff == 0 ? $"Cash handed over by {x.Name}"
                : diff < 0 ? $"Cash handed over by {x.Name}; short by {-diff:0.00}" : $"Cash handed over by {x.Name}; excess {diff:0.00}";
            var voucher = await LedgerService.PostAsync(conn, tx, ctx.BranchId, date, VoucherTypes.Contra, "CASH_HANDOVER", narration,
                $"cash-handover-{x.Id}", x.CashierId, lines, x.CashierId == ctx.UserId ? null : ctx.UserId);
            await conn.ExecuteAsync(
                "UPDATE cash_handover SET status = 'ACCEPTED', decided_by = @u, decided_at = now(), decision_note = @note, voucher_id = @v WHERE id = @id",
                new { u = ctx.UserId, note = Clean(req.Note), v = voucher.Id, id }, tx);
            await Audit.WriteAsync(conn, tx, ctx, "CASH_HANDOVER_ACCEPTED", "voucher", voucher.VoucherNo,
                new { drawer = x.AccountNo, counted = x.Counted, book = x.Book, difference = diff });
            return await OneAsync(conn, tx, id);
        });
    }

    public static async Task<CashHandover> ReturnAsync(NpgsqlConnection conn, RequestContext ctx, long id, CashDecision req)
    {
        ctx.Require("txn.approve");
        var note = Clean(req.Note) ?? throw new DomainException("VALIDATION", "say why it should be counted again");
        return await conn.InTransactionAsync(async tx =>
        {
            var n = await conn.ExecuteAsync(
                """
                UPDATE cash_handover SET status = 'RETURNED', decided_by = @u, decided_at = now(), decision_note = @note
                 WHERE id = @id AND branch_id = @b AND status = 'SUBMITTED'
                """, new { u = ctx.UserId, note, id, b = ctx.BranchId }, tx);
            if (n == 0) throw DomainException.Conflict("HANDOVER_DECIDED", "This count has already been decided");
            await Audit.WriteAsync(conn, tx, ctx, "CASH_RECOUNT_ASKED", "cash_handover", id.ToString(), new { note });
            return await OneAsync(conn, tx, id);
        });
    }

    /// <summary>The manager gives cash from the safe to a cashier's drawer, usually in the morning.</summary>
    public static async Task<CashPosted> IssueAsync(NpgsqlConnection conn, RequestContext ctx, CashIssueInput req)
    {
        ctx.Require("txn.approve");
        if (string.IsNullOrWhiteSpace(req.IdempotencyKey)) throw new DomainException("VALIDATION", "idempotencyKey is required");
        if (req.Amount <= 0 || req.Amount != Math.Round(req.Amount, 2)) throw new DomainException("VALIDATION", "enter the amount to give");
        return await conn.InTransactionAsync(async tx =>
        {
            var date = await LedgerService.OpenDayAsync(conn, tx, ctx.BranchId);
            var d = await conn.QuerySingleOrDefaultAsync<(long Id, long UserId, string Name)?>(
                "SELECT id, user_id, owner_name FROM sub_account WHERE account_no = @a AND owner_type = 'TELLER' AND branch_id = @b AND status = 'ACTIVE'",
                new { a = req.DrawerAccountNo, b = ctx.BranchId }, tx) ?? throw DomainException.NotFound("Cash drawer");
            var drawer = d;
            if (await conn.ExecuteScalarAsync<bool>("SELECT EXISTS (SELECT 1 FROM cash_handover WHERE drawer_id = @id AND status = 'SUBMITTED')", new { id = drawer.Id }, tx))
                throw DomainException.Conflict("HANDOVER_WAITING", "This drawer's count is waiting; decide it first");
            var safe = await SafeBalanceAsync(conn, tx, ctx.BranchId);
            if (req.Amount > safe) throw new DomainException("SAFE_SHORT", $"The safe holds only ₹{safe:0.00}");
            var v = await LedgerService.PostAsync(conn, tx, ctx.BranchId, date, VoucherTypes.Contra, "CASH_ISSUE",
                Clean(req.Note) ?? $"Cash given to {drawer.Name}", req.IdempotencyKey, ctx.UserId,
                [PostingLine.Dr(DrawerGl, req.Amount, req.DrawerAccountNo), PostingLine.Cr(SafeGl, req.Amount)]);
            if (!v.Replayed)
                await Audit.WriteAsync(conn, tx, ctx, "CASH_ISSUED", "voucher", v.VoucherNo, new { drawer = req.DrawerAccountNo, amount = req.Amount });
            return new CashPosted(v.Id, v.VoucherNo, await SafeBalanceAsync(conn, tx, ctx.BranchId));
        });
    }

    private static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim()[..Math.Min(s.Trim().Length, 300)];
}

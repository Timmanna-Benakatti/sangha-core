using Dapper;
using Npgsql;
using Sangha.Core.Common;

namespace Sangha.Core.Reports;

// ---------------------------------------------------------------------------
// Books and statements: cash book, receipts and payments, profit and loss,
// balance sheet. Everything is read from posted vouchers, so the statements
// always agree with the trial balance. The OPENING voucher brings balances in
// at cutover; it is never shown as a receipt or payment.
// ---------------------------------------------------------------------------

public sealed record CashBookLine(long VoucherId, string VoucherNo, string EventCode, string? Narration,
    string ParticularsEn, string ParticularsKn, string? MemberName, decimal Receipt, decimal Payment);

public sealed record CashBookDay(DateOnly Date, decimal Opening, IReadOnlyList<CashBookLine> Lines,
    decimal Receipts, decimal Payments, decimal Closing);

public sealed record CashBook(DateOnly From, DateOnly To, bool AllBranches, decimal Opening, IReadOnlyList<CashBookDay> Days,
    decimal Receipts, decimal Payments, decimal Closing);

/// <summary>One ledger head's amount, with its group for sub-totals.</summary>
public sealed record HeadAmount(string GroupCode, string GroupNameEn, string GroupNameKn,
    string GlCode, string NameEn, string NameKn, decimal Amount, decimal Previous);

public sealed record ReceiptsPayments(DateOnly From, DateOnly To, bool AllBranches,
    IReadOnlyList<HeadAmount> OpeningBalances, IReadOnlyList<HeadAmount> Receipts, IReadOnlyList<HeadAmount> Payments,
    IReadOnlyList<HeadAmount> ClosingBalances, decimal OpeningTotal, decimal ReceiptTotal, decimal PaymentTotal, decimal ClosingTotal);

/// <summary>A statement line (share capital, deposits, interest earned...) with the ledgers under it.</summary>
public sealed record StatementLine(string Code, string NameEn, string NameKn, decimal Amount, decimal Previous, IReadOnlyList<HeadAmount> Heads);

public sealed record ProfitLoss(DateOnly From, DateOnly To, DateOnly PrevFrom, DateOnly PrevTo, bool AllBranches,
    IReadOnlyList<StatementLine> Income, IReadOnlyList<StatementLine> Expenses,
    decimal TotalIncome, decimal TotalExpenses, decimal NetProfit,
    decimal PrevIncome, decimal PrevExpenses, decimal PrevNetProfit);

public sealed record BalanceSheet(DateOnly AsOf, DateOnly PrevAsOf, string FinancialYear, bool AllBranches,
    IReadOnlyList<StatementLine> CapitalAndLiabilities, IReadOnlyList<StatementLine> Assets,
    decimal TotalLiabilities, decimal TotalAssets, decimal PrevTotalLiabilities, decimal PrevTotalAssets,
    decimal ProfitThisYear, decimal ProfitEarlierYears);

/// <summary>A ledger head over a period. Balances are signed debit-positive; the screen shows Dr or Cr.</summary>
public sealed record AccountsRow(string GroupCode, string GroupNameEn, string GroupNameKn, string Statement, string GlCode, string NameEn, string NameKn,
    decimal Opening, decimal Debit, decimal Credit, decimal Closing);

public sealed record AccountsReport(DateOnly From, DateOnly To, bool AllBranches, IReadOnlyList<AccountsRow> Rows,
    decimal TotalDebit, decimal TotalCredit);

/// <summary>Cash or one bank account over a period: what it held, what came in, what went out (contra included).</summary>
public sealed record MoneyRow(string GlCode, string NameEn, string NameKn, bool IsCash, decimal Opening, decimal In, decimal Out, decimal Closing);

public sealed record CashBankPosition(DateOnly From, DateOnly To, bool AllBranches, IReadOnlyList<MoneyRow> Rows,
    decimal CashClosing, decimal BankClosing, decimal TotalClosing);

public static class FinancialReports
{
    /// <summary>Ledgers that hold cash (safe, tellers' drawers, agents).</summary>
    private const string CashLedgers = "SELECT code FROM gl_account WHERE level = 3 AND parent_code = '3100'";
    /// <summary>Ledgers that hold cash or bank money.</summary>
    private const string MoneyLedgers = "SELECT code FROM gl_account WHERE level = 3 AND report_line_code = 'BS_AST_CASH_BANK'";

    public static DateOnly FyStart(DateOnly d) => new(d.Month >= 4 ? d.Year : d.Year - 1, 4, 1);
    public static string FyLabel(DateOnly d) { var s = FyStart(d).Year; return $"{s}-{(s + 1) % 100:00}"; }

    private static void Check(RequestContext ctx, bool allBranches, DateOnly from, DateOnly to)
    {
        ctx.Require("report.view");
        if (allBranches && ctx.Role is not ("ADMIN" or "MANAGER" or "AUDITOR"))
            throw DomainException.Forbidden("Only managers and auditors can see all branches together");
        if (to < from) throw new DomainException("BAD_PERIOD", "The period ends before it starts");
        if (to.DayNumber - from.DayNumber > 3 * 366) throw new DomainException("BAD_PERIOD", "Choose a period of three years or less");
    }

    // -----------------------------------------------------------------------
    // Cash book
    // -----------------------------------------------------------------------

    public static async Task<CashBook> CashBookAsync(NpgsqlConnection conn, RequestContext ctx, DateOnly from, DateOnly to, bool allBranches)
    {
        Check(ctx, allBranches, from, to);
        var p = new { all = allBranches, b = ctx.BranchId, from, to };

        var opening = await conn.ExecuteScalarAsync<decimal>(
            $"""
            SELECT coalesce(sum(vl.debit - vl.credit), 0)
              FROM voucher_line vl JOIN voucher v ON v.id = vl.voucher_id
             WHERE vl.gl_code IN ({CashLedgers}) AND (@all OR v.branch_id = @b)
               AND (v.business_date < @from OR (v.event_code = 'OPENING' AND v.business_date <= @to))
            """, p);

        // One row per voucher that changed the cash held. Moving cash between the safe and drawers changes nothing and is left out.
        var rows = (await conn.QueryAsync<CashRow>(
            $"""
            WITH c AS (
                SELECT v.id, v.voucher_no, v.business_date, v.event_code, v.narration,
                       sum(vl.debit - vl.credit) FILTER (WHERE vl.gl_code IN ({CashLedgers})) AS net
                  FROM voucher v JOIN voucher_line vl ON vl.voucher_id = v.id
                 WHERE (@all OR v.branch_id = @b) AND v.business_date BETWEEN @from AND @to AND v.event_code <> 'OPENING'
                 GROUP BY v.id
                HAVING bool_or(vl.gl_code IN ({CashLedgers}))
            )
            SELECT c.id AS "VoucherId", c.voucher_no AS "VoucherNo", c.business_date AS "Date", c.event_code AS "EventCode",
                   c.narration AS "Narration", c.net AS "Net",
                   coalesce((SELECT string_agg(DISTINCT g.name_en, ', ') FROM voucher_line x JOIN gl_account g ON g.code = x.gl_code
                              WHERE x.voucher_id = c.id AND x.gl_code NOT IN ({CashLedgers})), '') AS "HeadsEn",
                   coalesce((SELECT string_agg(DISTINCT g.name_kn, ', ') FROM voucher_line x JOIN gl_account g ON g.code = x.gl_code
                              WHERE x.voucher_id = c.id AND x.gl_code NOT IN ({CashLedgers})), '') AS "HeadsKn",
                   (SELECT string_agg(DISTINCT s.owner_name || ' ' || s.account_no, ', ') FROM voucher_line x JOIN sub_account s ON s.id = x.sub_account_id
                     WHERE x.voucher_id = c.id AND x.gl_code NOT IN ({CashLedgers}) AND s.owner_type = 'MEMBER') AS "MemberName"
              FROM c
             WHERE c.net <> 0
             ORDER BY c.business_date, c.id
            """, p)).ToList();

        var days = new List<CashBookDay>();
        var running = opening;
        foreach (var g in rows.GroupBy(r => r.Date))
        {
            var lines = g.Select(r => new CashBookLine(r.VoucherId, r.VoucherNo, r.EventCode, r.Narration,
                r.HeadsEn, r.HeadsKn, r.MemberName, r.Net > 0 ? r.Net : 0, r.Net < 0 ? -r.Net : 0)).ToList();
            var rec = lines.Sum(l => l.Receipt); var pay = lines.Sum(l => l.Payment);
            days.Add(new CashBookDay(g.Key, running, lines, rec, pay, running + rec - pay));
            running += rec - pay;
        }
        var receipts = days.Sum(d => d.Receipts); var payments = days.Sum(d => d.Payments);
        return new CashBook(from, to, allBranches, opening, days, receipts, payments, opening + receipts - payments);
    }

    // -----------------------------------------------------------------------
    // Receipts and payments
    // -----------------------------------------------------------------------

    public static async Task<ReceiptsPayments> ReceiptsPaymentsAsync(NpgsqlConnection conn, RequestContext ctx, DateOnly from, DateOnly to, bool allBranches)
    {
        Check(ctx, allBranches, from, to);
        var p = new { all = allBranches, b = ctx.BranchId, from, to };

        async Task<List<HeadAmount>> BalancesAsync(bool closing) => (await conn.QueryAsync<HeadAmount>(
            $"""
            SELECT g.parent_code AS "GroupCode", pg.name_en AS "GroupNameEn", pg.name_kn AS "GroupNameKn",
                   g.code AS "GlCode", g.name_en AS "NameEn", g.name_kn AS "NameKn",
                   coalesce(sum(vl.debit - vl.credit), 0) AS "Amount", 0::numeric AS "Previous"
              FROM gl_account g
              JOIN gl_account pg ON pg.code = g.parent_code
              LEFT JOIN (voucher_line vl JOIN voucher v ON v.id = vl.voucher_id
                         AND (@all OR v.branch_id = @b)
                         AND (v.business_date {(closing ? "<= @to" : "< @from")} OR (v.event_code = 'OPENING' AND v.business_date <= @to)))
                     ON vl.gl_code = g.code
             WHERE g.code IN ({MoneyLedgers})
             GROUP BY g.id, pg.id
             ORDER BY g.code
            """, p)).ToList();

        // Each line of a voucher that moved money, other than the money lines themselves:
        // a credit is money received for that head, a debit is money paid for it.
        var moves = (await conn.QueryAsync<MoveRow>(
            $"""
            WITH mv AS (
                SELECT v.id FROM voucher v JOIN voucher_line vl ON vl.voucher_id = v.id
                 WHERE (@all OR v.branch_id = @b) AND v.business_date BETWEEN @from AND @to AND v.event_code <> 'OPENING'
                 GROUP BY v.id HAVING bool_or(vl.gl_code IN ({MoneyLedgers}))
            )
            SELECT g.parent_code AS "GroupCode", pg.name_en AS "GroupNameEn", pg.name_kn AS "GroupNameKn",
                   g.code AS "GlCode", g.name_en AS "NameEn", g.name_kn AS "NameKn",
                   sum(vl.credit) AS "Received", sum(vl.debit) AS "Paid"
              FROM mv JOIN voucher_line vl ON vl.voucher_id = mv.id
              JOIN gl_account g  ON g.code = vl.gl_code
              JOIN gl_account pg ON pg.code = g.parent_code
             WHERE vl.gl_code NOT IN ({MoneyLedgers})
             GROUP BY g.id, pg.id
             ORDER BY g.code
            """, p)).ToList();

        var opening = (await BalancesAsync(false)).Where(h => h.Amount != 0).ToList();
        var closing = (await BalancesAsync(true)).Where(h => h.Amount != 0).ToList();
        var receipts = moves.Where(m => m.Received > 0).Select(m => m.Head(m.Received)).ToList();
        var payments = moves.Where(m => m.Paid > 0).Select(m => m.Head(m.Paid)).ToList();
        return new ReceiptsPayments(from, to, allBranches, opening, receipts, payments, closing,
            opening.Sum(h => h.Amount), receipts.Sum(h => h.Amount), payments.Sum(h => h.Amount), closing.Sum(h => h.Amount));
    }

    // -----------------------------------------------------------------------
    // Profit and loss
    // -----------------------------------------------------------------------

    public static async Task<ProfitLoss> ProfitLossAsync(NpgsqlConnection conn, RequestContext ctx, DateOnly from, DateOnly to, bool allBranches)
    {
        Check(ctx, allBranches, from, to);
        var prevFrom = from.AddYears(-1); var prevTo = to.AddYears(-1);
        var heads = (await conn.QueryAsync<StatementRow>(
            """
            SELECT g.report_line_code AS "LineCode", g.code AS "GlCode", g.name_en AS "NameEn", g.name_kn AS "NameKn",
                   coalesce(sum(CASE WHEN v.business_date BETWEEN @from AND @to THEN vl.credit - vl.debit END), 0) AS "Credit",
                   coalesce(sum(CASE WHEN v.business_date BETWEEN @prevFrom AND @prevTo THEN vl.credit - vl.debit END), 0) AS "PrevCredit"
              FROM gl_account g
              JOIN report_line rl ON rl.code = g.report_line_code AND rl.statement = 'PL'
              LEFT JOIN (voucher_line vl JOIN voucher v ON v.id = vl.voucher_id AND (@all OR v.branch_id = @b)) ON vl.gl_code = g.code
             WHERE g.level = 3
             GROUP BY g.id
            """, new { all = allBranches, b = ctx.BranchId, from, to, prevFrom, prevTo })).ToList();
        var lines = await LinesAsync(conn, "PL");

        var income = Build(lines, heads, "INCOME", +1);
        var expenses = Build(lines, heads, "EXPENSE", -1);
        decimal ti = income.Sum(l => l.Amount), te = expenses.Sum(l => l.Amount);
        decimal pi = income.Sum(l => l.Previous), pe = expenses.Sum(l => l.Previous);
        return new ProfitLoss(from, to, prevFrom, prevTo, allBranches, income, expenses, ti, te, ti - te, pi, pe, pi - pe);
    }

    // -----------------------------------------------------------------------
    // Balance sheet
    // -----------------------------------------------------------------------

    public static async Task<BalanceSheet> BalanceSheetAsync(NpgsqlConnection conn, RequestContext ctx, DateOnly asOf, bool allBranches)
    {
        var fyStart = FyStart(asOf);
        var prevAsOf = fyStart.AddDays(-1);
        Check(ctx, allBranches, prevAsOf, asOf);
        var p = new { all = allBranches, b = ctx.BranchId, asOf, prevAsOf, fyStart, prevFyStart = fyStart.AddYears(-1) };

        // Balances as credit minus debit: positive for capital and liabilities, negative for assets
        var heads = (await conn.QueryAsync<StatementRow>(
            """
            SELECT g.report_line_code AS "LineCode", g.code AS "GlCode", g.name_en AS "NameEn", g.name_kn AS "NameKn",
                   coalesce(sum(vl.credit - vl.debit) FILTER (WHERE v.business_date <= @asOf), 0) AS "Credit",
                   coalesce(sum(vl.credit - vl.debit) FILTER (WHERE v.business_date <= @prevAsOf), 0) AS "PrevCredit"
              FROM gl_account g
              JOIN report_line rl ON rl.code = g.report_line_code AND rl.statement = 'BS'
              LEFT JOIN (voucher_line vl JOIN voucher v ON v.id = vl.voucher_id AND (@all OR v.branch_id = @b)) ON vl.gl_code = g.code
             WHERE g.level = 3
             GROUP BY g.id
            """, p)).ToList();

        // Profit not yet carried to reserves: this year's, and that of earlier years (no year has been closed yet)
        var pl = await conn.QuerySingleAsync<PlSplit>(
            """
            SELECT coalesce(sum(vl.credit - vl.debit) FILTER (WHERE v.business_date BETWEEN @fyStart AND @asOf), 0) AS "ThisYear",
                   coalesce(sum(vl.credit - vl.debit) FILTER (WHERE v.business_date < @fyStart), 0) AS "Earlier",
                   coalesce(sum(vl.credit - vl.debit) FILTER (WHERE v.business_date BETWEEN @prevFyStart AND @prevAsOf), 0) AS "PrevThisYear",
                   coalesce(sum(vl.credit - vl.debit) FILTER (WHERE v.business_date < @prevFyStart), 0) AS "PrevEarlier"
              FROM voucher_line vl
              JOIN voucher v ON v.id = vl.voucher_id AND (@all OR v.branch_id = @b)
              JOIN gl_account g ON g.code = vl.gl_code
              JOIN report_line rl ON rl.code = g.report_line_code AND rl.statement = 'PL'
            """, p);

        var lines = await LinesAsync(conn, "BS");
        var liab = Build(lines, heads, "CAPITAL", +1).Concat(Build(lines, heads, "LIABILITY", +1)).ToList();
        var assets = Build(lines, heads, "ASSET", -1);

        // Show this year's and earlier years' profit under the profit and loss line
        var plHeads = new List<HeadAmount>();
        if (pl.Earlier != 0 || pl.PrevEarlier != 0)
            plHeads.Add(new HeadAmount("BS_CAP_PL", "", "", "PL-EARLIER", "Profit of earlier years", "ಹಿಂದಿನ ವರ್ಷಗಳ ಲಾಭ", pl.Earlier, pl.PrevEarlier));
        plHeads.Add(new HeadAmount("BS_CAP_PL", "", "", "PL-YEAR", "Profit for the year", "ಈ ವರ್ಷದ ಲಾಭ", pl.ThisYear, pl.PrevThisYear));
        var idx = liab.FindIndex(l => l.Code == "BS_CAP_PL");
        if (idx >= 0)
        {
            var l = liab[idx];
            liab[idx] = l with { Amount = l.Amount + pl.ThisYear + pl.Earlier, Previous = l.Previous + pl.PrevThisYear + pl.PrevEarlier,
                Heads = l.Heads.Concat(plHeads).ToList() };
        }

        return new BalanceSheet(asOf, prevAsOf, FyLabel(asOf), allBranches, liab, assets,
            liab.Sum(l => l.Amount), assets.Sum(l => l.Amount), liab.Sum(l => l.Previous), assets.Sum(l => l.Previous),
            pl.ThisYear, pl.Earlier);
    }

    // -----------------------------------------------------------------------
    // Accounts report: every head with opening, debits, credits and closing
    // -----------------------------------------------------------------------

    public static async Task<AccountsReport> AccountsAsync(NpgsqlConnection conn, RequestContext ctx, DateOnly from, DateOnly to, bool allBranches)
    {
        Check(ctx, allBranches, from, to);
        // Income and expense heads start again each financial year; balance-sheet heads carry on
        var rows = (await conn.QueryAsync<AccountsRow>(
            """
            SELECT g.parent_code AS "GroupCode", pg.name_en AS "GroupNameEn", pg.name_kn AS "GroupNameKn", rl.statement AS "Statement",
                   g.code AS "GlCode", g.name_en AS "NameEn", g.name_kn AS "NameKn",
                   coalesce(sum(vl.debit - vl.credit) FILTER (WHERE (v.business_date < @from OR (v.event_code = 'OPENING' AND v.business_date <= @to))
                                                             AND (rl.statement = 'BS' OR v.business_date >= @fyStart)), 0) AS "Opening",
                   coalesce(sum(vl.debit)  FILTER (WHERE v.business_date BETWEEN @from AND @to AND v.event_code <> 'OPENING'), 0) AS "Debit",
                   coalesce(sum(vl.credit) FILTER (WHERE v.business_date BETWEEN @from AND @to AND v.event_code <> 'OPENING'), 0) AS "Credit",
                   0::numeric AS "Closing"
              FROM gl_account g
              JOIN gl_account pg ON pg.code = g.parent_code
              JOIN report_line rl ON rl.code = g.report_line_code
              JOIN voucher_line vl ON vl.gl_code = g.code
              JOIN voucher v ON v.id = vl.voucher_id AND (@all OR v.branch_id = @b) AND v.business_date <= @to
             WHERE g.level = 3
             GROUP BY g.id, pg.id, rl.statement
             ORDER BY g.code
            """, new { all = allBranches, b = ctx.BranchId, from, to, fyStart = FyStart(from) }))
            .Select(r => r with { Closing = r.Opening + r.Debit - r.Credit })
            .Where(r => r.Opening != 0 || r.Debit != 0 || r.Credit != 0).ToList();
        return new AccountsReport(from, to, allBranches, rows, rows.Sum(r => r.Debit), rows.Sum(r => r.Credit));
    }

    // -----------------------------------------------------------------------
    // Cash and bank position
    // -----------------------------------------------------------------------

    public static async Task<CashBankPosition> CashBankAsync(NpgsqlConnection conn, RequestContext ctx, DateOnly from, DateOnly to, bool allBranches)
    {
        Check(ctx, allBranches, from, to);
        var rows = (await conn.QueryAsync<MoneyRow>(
            $"""
            SELECT g.code AS "GlCode", g.name_en AS "NameEn", g.name_kn AS "NameKn", g.parent_code = '3100' AS "IsCash",
                   coalesce(sum(vl.debit - vl.credit) FILTER (WHERE v.business_date < @from OR (v.event_code = 'OPENING' AND v.business_date <= @to)), 0) AS "Opening",
                   coalesce(sum(vl.debit)  FILTER (WHERE v.business_date BETWEEN @from AND @to AND v.event_code <> 'OPENING'), 0) AS "In",
                   coalesce(sum(vl.credit) FILTER (WHERE v.business_date BETWEEN @from AND @to AND v.event_code <> 'OPENING'), 0) AS "Out",
                   0::numeric AS "Closing"
              FROM gl_account g
              LEFT JOIN (voucher_line vl JOIN voucher v ON v.id = vl.voucher_id AND (@all OR v.branch_id = @b) AND v.business_date <= @to)
                     ON vl.gl_code = g.code
             WHERE g.code IN ({MoneyLedgers}) AND g.is_active
             GROUP BY g.id
             ORDER BY g.code
            """, new { all = allBranches, b = ctx.BranchId, from, to }))
            .Select(r => r with { Closing = r.Opening + r.In - r.Out }).ToList();
        decimal cash = rows.Where(r => r.IsCash).Sum(r => r.Closing), bank = rows.Where(r => !r.IsCash).Sum(r => r.Closing);
        return new CashBankPosition(from, to, allBranches, rows, cash, bank, cash + bank);
    }

    // -----------------------------------------------------------------------
    // Trial balance as on a date
    // -----------------------------------------------------------------------

    public static async Task<TrialBalance> TrialBalanceAsync(NpgsqlConnection conn, RequestContext ctx, DateOnly asOf, bool allBranches)
    {
        Check(ctx, allBranches, asOf, asOf);
        var rows = (await conn.QueryAsync<TrialBalanceRow>(
            """
            SELECT g.code AS "GlCode", g.name_en AS "NameEn", g.name_kn AS "NameKn",
                   greatest(sum(vl.debit - vl.credit), 0) AS "Debit", greatest(sum(vl.credit - vl.debit), 0) AS "Credit"
              FROM voucher_line vl
              JOIN voucher v ON v.id = vl.voucher_id AND (@all OR v.branch_id = @b) AND v.business_date <= @asOf
              JOIN gl_account g ON g.code = vl.gl_code
             GROUP BY g.id
            HAVING sum(vl.debit) <> sum(vl.credit)
             ORDER BY g.code
            """, new { all = allBranches, b = ctx.BranchId, asOf })).ToList();
        return new TrialBalance(asOf.ToDateTime(TimeOnly.MinValue), rows, rows.Sum(r => r.Debit), rows.Sum(r => r.Credit));
    }

    // -----------------------------------------------------------------------

    private static async Task<List<LineRow>> LinesAsync(NpgsqlConnection conn, string statement) =>
        (await conn.QueryAsync<LineRow>(
            """SELECT code AS "Code", side AS "Side", name_en AS "NameEn", name_kn AS "NameKn" FROM report_line WHERE statement = @statement ORDER BY sort_order""",
            new { statement })).ToList();

    /// <summary>Statement lines of one side, each with its non-zero ledgers. sign turns credit-minus-debit into the side's natural sign.</summary>
    private static List<StatementLine> Build(List<LineRow> lines, List<StatementRow> heads, string side, int sign) =>
        lines.Where(l => l.Side == side).Select(l =>
        {
            var hs = heads.Where(h => h.LineCode == l.Code && (h.Credit != 0 || h.PrevCredit != 0))
                .OrderBy(h => h.GlCode)
                .Select(h => new HeadAmount(l.Code, l.NameEn, l.NameKn, h.GlCode, h.NameEn, h.NameKn, sign * h.Credit, sign * h.PrevCredit)).ToList();
            return new StatementLine(l.Code, l.NameEn, l.NameKn, hs.Sum(h => h.Amount), hs.Sum(h => h.Previous), hs);
        }).ToList();

    private sealed record CashRow(long VoucherId, string VoucherNo, DateOnly Date, string EventCode, string? Narration, decimal Net,
        string HeadsEn, string HeadsKn, string? MemberName);

    private sealed record MoveRow(string GroupCode, string GroupNameEn, string GroupNameKn, string GlCode, string NameEn, string NameKn,
        decimal Received, decimal Paid)
    {
        public HeadAmount Head(decimal amount) => new(GroupCode, GroupNameEn, GroupNameKn, GlCode, NameEn, NameKn, amount, 0);
    }

    private sealed record StatementRow(string LineCode, string GlCode, string NameEn, string NameKn, decimal Credit, decimal PrevCredit);
    private sealed record LineRow(string Code, string Side, string NameEn, string NameKn);
    private sealed record PlSplit(decimal ThisYear, decimal Earlier, decimal PrevThisYear, decimal PrevEarlier);
}

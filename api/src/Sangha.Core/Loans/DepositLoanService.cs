using System.Text.Json;
using Dapper;
using Npgsql;
using Sangha.Core.Common;
using Sangha.Core.Data;
using Sangha.Core.Ledger;

namespace Sangha.Core.Loans;

public sealed record DlSettings(decimal Ltv, decimal Margin, decimal Penal, decimal MinAmount, decimal PigmyLtv = 75);
public sealed record DlQuote(string DepositAccountNo, string DepositKind, long MemberId, string MemberName, decimal DepositBalance, decimal DepositRate,
    DateOnly DepositMaturity, decimal Ltv, decimal Eligible, decimal Rate, decimal PenalRate, DateOnly DueDate, decimal MinAmount, long? LienLoanId,
    string? LienAccountNo, string? Problem);
public sealed record DlOpenInput(string DepositAccountNo, decimal Amount, string DisburseTo, string IdempotencyKey);
public sealed record DlPayInput(decimal Amount, string Via, string IdempotencyKey);
public sealed record DlCloseInput(string Via, string IdempotencyKey);
public sealed record DlPayResult(long VoucherId, string VoucherNo, decimal Penal, decimal Interest, decimal Principal, decimal Outstanding, bool Closed);
public sealed record DlTxn(long VoucherId, string VoucherNo, DateTimeOffset PostedAt, DateOnly BusinessDate, string Kind, decimal Principal,
    decimal Interest, decimal Penal, string? Narration, string By, bool Reversed);
public sealed record DlView(long Id, string AccountNo, string Status, long MemberId, string MemberNo, string MemberName, string? MemberNameKn,
    string DepositAccountNo, string DepositKind, string DepositStatus, decimal DepositBalance, decimal DepositRate, decimal Ltv, DateOnly SanctionedOn,
    DateOnly DueDate, decimal Principal, decimal Outstanding, decimal Rate, decimal PenalRate, decimal InterestPaid, decimal PenalPaid,
    string DisburseTo, DateOnly? ClosedOn, string? ClosedBy, long? OpenVoucherId, string? OpenVoucherNo, long? CloseVoucherId, string? CloseVoucherNo,
    string CreatedBy, DateOnly BusinessDate, GoldDues? Dues, GoldDues? ClosingDues, IReadOnlyList<DlTxn> Transactions);
public sealed record DlListItem(long Id, string AccountNo, long MemberId, string MemberNo, string MemberName, string? MemberNameKn,
    string DepositAccountNo, string DepositKind, DateOnly SanctionedOn, DateOnly DueDate, decimal Principal, decimal Outstanding, decimal Rate,
    string Status, DateOnly? ClosedOn, string? ClosedBy);
public sealed record DlList(IReadOnlyList<DlListItem> Items, int Count, decimal TotalOutstanding, DateOnly BusinessDate, int Active, int Overdue, int Closed);
public sealed record DlLien(long Id, string AccountNo, decimal Outstanding, decimal ToSettle, DateOnly DueDate);

/// <summary>
/// Loans against a member's own FD or RD. The deposit is the security: the loan is limited to a share of its balance,
/// runs until the deposit matures, and is settled from the deposit's proceeds if it is still open when the deposit is closed.
/// </summary>
public static class DepositLoanService
{
    private const string LoanGl = "3405";
    private const string InterestGl = "4105";
    private const string PenalGl = "4201";
    private const string CashGl = "3102";

    // ---------------- Settings ----------------

    private static DlSettings Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var r = doc.RootElement;
        decimal Get(string k, decimal d) => r.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDecimal() : d;
        return new DlSettings(Get("ltv", 90), Get("margin", 2), Get("penal", 2), Get("min_amount", 1000), Get("pigmy_ltv", 75));
    }

    private static async Task<(short Id, string Prefix, DlSettings Settings)> ProductAsync(NpgsqlConnection conn, NpgsqlTransaction? tx)
    {
        var p = await conn.QuerySingleOrDefaultAsync<(short Id, string Prefix, string Rules)>(
            "SELECT id, account_prefix, rules::text FROM product WHERE code = 'DL' AND is_active", transaction: tx);
        if (p.Prefix is null) throw DomainException.NotFound("Loan against deposit product");
        return (p.Id, p.Prefix, Parse(p.Rules));
    }

    public static async Task<DlSettings> SettingsAsync(NpgsqlConnection conn, RequestContext ctx)
    {
        ctx.Require("member.view");
        return (await ProductAsync(conn, null)).Settings;
    }

    public static async Task<DlSettings> SaveSettingsAsync(NpgsqlConnection conn, RequestContext ctx, DlSettings s)
    {
        ctx.Require("settings.edit");
        if (s.Ltv is < 10 or > 95 || s.PigmyLtv is < 10 or > 95) throw new DomainException("VALIDATION", "lend between 10% and 95% of the deposit");
        if (s.Margin is < 0 or > 6 || s.Penal is < 0 or > 6) throw new DomainException("VALIDATION", "margin and penal interest must be 0% to 6%");
        if (s.MinAmount < 100) throw new DomainException("VALIDATION", "the smallest loan must be at least ₹100");
        await conn.InTransactionAsync(async tx =>
        {
            var before = (await ProductAsync(conn, tx)).Settings;
            await conn.ExecuteAsync("UPDATE product SET rules = rules || @r::jsonb WHERE code = 'DL'",
                new { r = JsonSerializer.Serialize(new { ltv = s.Ltv, margin = s.Margin, penal = s.Penal, min_amount = s.MinAmount, pigmy_ltv = s.PigmyLtv }) }, tx);
            await Audit.WriteAsync(conn, tx, ctx, "SETTING_CHANGED", "product", "DL", new { section = "DEPOSIT_LOAN", before, after = s });
            return 0;
        });
        return (await ProductAsync(conn, null)).Settings;
    }

    // ---------------- The deposit as security ----------------

    private sealed record Deposit(long Id, string AccountNo, short BranchId, string Kind, string Status, long MemberId, string MemberName,
        decimal Balance, decimal Rate, DateOnly Maturity);

    private static async Task<Deposit?> DepositAsync(NpgsqlConnection conn, NpgsqlTransaction? tx, string accountNo, bool forUpdate = false) =>
        await conn.QuerySingleOrDefaultAsync<Deposit>(
            """
            SELECT s.id AS "Id", s.account_no AS "AccountNo", s.branch_id AS "BranchId", p.kind AS "Kind",
                   coalesce(f.status, r.status, g.status, s.status) AS "Status", s.member_id AS "MemberId", m.name_en AS "MemberName",
                   coalesce(ab.balance, 0) AS "Balance", coalesce(f.rate, r.rate, g.rate) AS "Rate", coalesce(f.maturity_date, r.maturity_date, g.maturity_date) AS "Maturity"
              FROM sub_account s
              JOIN product p ON p.id = s.product_id
              JOIN member m ON m.id = s.member_id
              LEFT JOIN fd_account f ON f.sub_account_id = s.id
              LEFT JOIN rd_account r ON r.sub_account_id = s.id
              LEFT JOIN pg_account g ON g.sub_account_id = s.id
              LEFT JOIN account_balance ab ON ab.sub_account_id = s.id
             WHERE s.account_no = @accountNo AND p.kind IN ('FIXED', 'RECURRING', 'PIGMY')
            """ + (forUpdate ? " FOR UPDATE OF s" : ""), new { accountNo }, tx);

    private static async Task<DlQuote> BuildQuoteAsync(NpgsqlConnection conn, NpgsqlTransaction? tx, string depositAccountNo, DateOnly day, bool forUpdate = false)
    {
        var d = await DepositAsync(conn, tx, depositAccountNo, forUpdate) ?? throw DomainException.NotFound("Deposit");
        var s = (await ProductAsync(conn, tx)).Settings;
        var lien = await conn.QuerySingleOrDefaultAsync<(long Id, string AccountNo)?>(
            "SELECT l.id, s.account_no FROM dl_loan l JOIN sub_account s ON s.id = l.sub_account_id WHERE l.deposit_account_id = @id AND l.status = 'ACTIVE'",
            new { id = d.Id }, tx);
        // A pigmy balance is built up a little at a time: a smaller share of it is lent
        var ltv = d.Kind == "PIGMY" ? s.PigmyLtv : s.Ltv;
        var eligible = Math.Floor(d.Balance * ltv / 100m);
        string? problem = d.Status != "ACTIVE" ? "This deposit is closed"
            : d.Maturity <= day ? "This deposit has matured; pay it out instead of lending against it"
            : lien is not null ? $"Loan {lien.Value.AccountNo} is already running against this deposit"
            : eligible < s.MinAmount ? $"The deposit is too small: up to ₹{eligible:0} can be lent, the smallest loan is ₹{s.MinAmount:0}"
            : null;
        return new DlQuote(d.AccountNo, d.Kind, d.MemberId, d.MemberName, d.Balance, d.Rate, d.Maturity, ltv, eligible, d.Rate + s.Margin, s.Penal,
            d.Maturity, s.MinAmount, lien?.Id, lien?.AccountNo, problem);
    }

    private static async Task<DateOnly> DayAsync(NpgsqlConnection conn, short branchId) =>
        await conn.QuerySingleOrDefaultAsync<DateOnly?>(
            "SELECT business_date FROM business_day WHERE branch_id = @b ORDER BY (state = 'OPEN') DESC, business_date DESC LIMIT 1",
            new { b = branchId }) ?? DateOnly.FromDateTime(DateTime.Today);

    public static async Task<DlQuote> QuoteAsync(NpgsqlConnection conn, RequestContext ctx, string depositAccountNo)
    {
        ctx.Require("member.view");
        return await BuildQuoteAsync(conn, null, depositAccountNo, await DayAsync(conn, ctx.BranchId));
    }

    // ---------------- Opening ----------------

    public static async Task<DlView> OpenAsync(NpgsqlConnection conn, RequestContext ctx, DlOpenInput req)
    {
        ctx.Require("loan.sanction");
        if (string.IsNullOrWhiteSpace(req.IdempotencyKey)) throw new DomainException("VALIDATION", "idempotencyKey is required");
        if (req.Amount <= 0 || req.Amount != Math.Round(req.Amount, 0)) throw new DomainException("VALIDATION", "enter the loan amount in whole rupees");
        var id = await conn.InTransactionAsync(async tx =>
        {
            var replay = await conn.QuerySingleOrDefaultAsync<long?>(
                "SELECT l.id FROM dl_loan l JOIN voucher v ON v.id = l.open_voucher_id WHERE v.idempotency_key = @k", new { k = req.IdempotencyKey }, tx);
            if (replay is { } r0) return r0;
            var day = await LedgerService.OpenDayAsync(conn, tx, ctx.BranchId);
            var q = await BuildQuoteAsync(conn, tx, req.DepositAccountNo, day, forUpdate: true);
            if (q.Problem is not null) throw DomainException.Conflict("NOT_ELIGIBLE", q.Problem);
            var dep = (await DepositAsync(conn, tx, req.DepositAccountNo))!;
            if (dep.BranchId != ctx.BranchId) throw new DomainException("OTHER_BRANCH_ACCOUNT", "Lend at the deposit's branch");
            if (req.Amount < q.MinAmount) throw new DomainException("VALIDATION", $"the smallest loan is ₹{q.MinAmount:0}");
            if (req.Amount > q.Eligible) throw new DomainException("VALIDATION", $"at most ₹{q.Eligible:0} can be lent against this deposit");

            PostingLine to;
            if (req.DisburseTo == "CASH") to = PostingLine.Cr(CashGl, req.Amount, await LedgerService.DrawerAsync(conn, tx, ctx.UserId, ctx.BranchId));
            else if (req.DisburseTo == "SB")
            {
                var sb = await conn.QuerySingleOrDefaultAsync<(string AccountNo, string Gl)>(
                    """
                    SELECT s.account_no, s.control_gl_code FROM sub_account s JOIN product p ON p.id = s.product_id
                     WHERE s.member_id = @m AND p.kind = 'SAVINGS' AND s.status = 'ACTIVE' ORDER BY s.id LIMIT 1
                    """, new { m = q.MemberId }, tx);
                if (sb.AccountNo is null) throw new DomainException("VALIDATION", "the member has no active savings account");
                to = PostingLine.Cr(sb.Gl, req.Amount, sb.AccountNo);
            }
            else throw new DomainException("VALIDATION", "pay the loan in cash or into the member's savings");

            var product = await ProductAsync(conn, tx);
            var subId = await conn.ExecuteScalarAsync<long>(
                """
                INSERT INTO sub_account (account_no, branch_id, owner_type, member_id, product_id, owner_name, control_gl_code, opened_on)
                VALUES (next_account_no(@prefix, @b), @b, 'MEMBER', @m, @p, @owner, @gl, @day) RETURNING id
                """, new { prefix = product.Prefix, b = ctx.BranchId, m = q.MemberId, p = product.Id, owner = q.MemberName, gl = LoanGl, day }, tx);
            var no = await conn.ExecuteScalarAsync<string>("SELECT account_no FROM sub_account WHERE id = @subId", new { subId }, tx);
            var voucher = await LedgerService.PostAsync(conn, tx, ctx.BranchId, day, req.DisburseTo == "CASH" ? VoucherTypes.Payment : VoucherTypes.Transfer,
                "DL_DISBURSE", $"Loan {no} against {q.DepositAccountNo} at {q.Rate:0.00}%, due {q.DueDate:dd-MM-yyyy}", req.IdempotencyKey, ctx.UserId,
                [PostingLine.Dr(LoanGl, req.Amount, no), to]);
            var loanId = await conn.ExecuteScalarAsync<long>(
                """
                INSERT INTO dl_loan (branch_id, sub_account_id, member_id, deposit_account_id, deposit_kind, deposit_balance, deposit_rate, ltv,
                                     sanctioned_on, due_date, principal, outstanding, rate, penal_rate, accrued_till, disburse_to, open_voucher_id, created_by)
                VALUES (@b, @subId, @m, @dep, @kind, @bal, @drate, @ltv, @day, @due, @amount, @amount, @rate, @penal, @day, @to, @v, @u) RETURNING id
                """, new
                {
                    b = ctx.BranchId, subId, m = q.MemberId, dep = dep.Id, kind = q.DepositKind, bal = q.DepositBalance, drate = q.DepositRate, ltv = q.Ltv,
                    day, due = q.DueDate, amount = req.Amount, rate = q.Rate, penal = q.PenalRate, to = req.DisburseTo, v = voucher.Id, u = ctx.UserId,
                }, tx);
            await Audit.WriteAsync(conn, tx, ctx, "DL_SANCTIONED", "voucher", voucher.VoucherNo,
                new { AccountNo = no, deposit = q.DepositAccountNo, amount = req.Amount, rate = q.Rate });
            return loanId;
        });
        return await GetAsync(conn, ctx, id);
    }

    // ---------------- Dues and repayment ----------------

    private sealed record Row(long Id, short BranchId, string AccountNo, string Status, long MemberId, string MemberNo, string MemberName, string? MemberNameKn,
        long DepositAccountId, string DepositAccountNo, string DepositKind, string DepositStatus, decimal DepositBalance, decimal DepositRate, decimal Ltv,
        DateOnly SanctionedOn, DateOnly DueDate, decimal Principal, decimal Outstanding, decimal Rate, decimal PenalRate, DateOnly AccruedTill,
        decimal InterestCarry, decimal PenalCarry, decimal InterestPaid, decimal PenalPaid, string DisburseTo, DateOnly? ClosedOn, string? ClosedBy,
        long? OpenVoucherId, string? OpenVoucherNo, long? CloseVoucherId, string? CloseVoucherNo, string CreatedBy);

    private const string Select =
        """
        SELECT l.id AS "Id", l.branch_id AS "BranchId", s.account_no AS "AccountNo", l.status AS "Status", l.member_id AS "MemberId",
               m.member_no AS "MemberNo", m.name_en AS "MemberName", m.name_kn AS "MemberNameKn", l.deposit_account_id AS "DepositAccountId",
               ds.account_no AS "DepositAccountNo", l.deposit_kind AS "DepositKind", ds.status AS "DepositStatus", coalesce(dab.balance, 0) AS "DepositBalance",
               l.deposit_rate AS "DepositRate", l.ltv AS "Ltv", l.sanctioned_on AS "SanctionedOn", l.due_date AS "DueDate", l.principal AS "Principal",
               l.outstanding AS "Outstanding", l.rate AS "Rate", l.penal_rate AS "PenalRate", l.accrued_till AS "AccruedTill",
               l.interest_carry AS "InterestCarry", l.penal_carry AS "PenalCarry", l.interest_paid AS "InterestPaid", l.penal_paid AS "PenalPaid",
               l.disburse_to AS "DisburseTo", l.closed_on AS "ClosedOn", l.closed_by AS "ClosedBy", l.open_voucher_id AS "OpenVoucherId",
               ov.voucher_no AS "OpenVoucherNo", l.close_voucher_id AS "CloseVoucherId", cv.voucher_no AS "CloseVoucherNo",
               coalesce(u.full_name, u.username) AS "CreatedBy"
          FROM dl_loan l
          JOIN sub_account s ON s.id = l.sub_account_id
          JOIN member m ON m.id = l.member_id
          JOIN sub_account ds ON ds.id = l.deposit_account_id
          LEFT JOIN account_balance dab ON dab.sub_account_id = ds.id
          LEFT JOIN voucher ov ON ov.id = l.open_voucher_id
          LEFT JOIN voucher cv ON cv.id = l.close_voucher_id
          JOIN app_user u ON u.id = l.created_by
        """;

    private static GoldDues DuesOf(Row l, DateOnly day, bool closing) =>
        GoldMath.Dues(l.Outstanding, l.Rate, l.PenalRate, l.SanctionedOn, l.DueDate, l.AccruedTill, l.InterestCarry, l.PenalCarry, l.InterestPaid, 0, day, closing);

    public static Task<DlPayResult> PayAsync(NpgsqlConnection conn, RequestContext ctx, long id, DlPayInput req)
    {
        ctx.Require("txn.post");
        if (req.Amount <= 0 || req.Amount != Math.Round(req.Amount, 2)) throw new DomainException("VALIDATION", "enter the amount paid");
        return CollectAsync(conn, ctx, id, req.Via, req.IdempotencyKey, closing: false, req.Amount);
    }

    public static Task<DlPayResult> CloseAsync(NpgsqlConnection conn, RequestContext ctx, long id, DlCloseInput req)
    {
        ctx.Require("txn.post");
        return CollectAsync(conn, ctx, id, req.Via, req.IdempotencyKey, closing: true, null);
    }

    private static async Task<DlPayResult> CollectAsync(NpgsqlConnection conn, RequestContext ctx, long id, string via, string key, bool closing, decimal? amount)
    {
        if (string.IsNullOrWhiteSpace(key)) throw new DomainException("VALIDATION", "idempotencyKey is required");
        if (via is not ("CASH" or "SB")) throw new DomainException("VALIDATION", "take the money in cash or from the member's savings");
        return await conn.InTransactionAsync(async tx =>
        {
            var replay = await conn.QuerySingleOrDefaultAsync<(long Id, string No)>("SELECT id, voucher_no FROM voucher WHERE idempotency_key = @k", new { k = key }, tx);
            if (replay.No is not null)
            {
                var st = await conn.QuerySingleAsync<(decimal Outstanding, string Status)>("SELECT outstanding, status FROM dl_loan WHERE id = @id", new { id }, tx);
                return new DlPayResult(replay.Id, replay.No, 0, 0, 0, st.Outstanding, st.Status == "CLOSED");
            }
            var day = await LedgerService.OpenDayAsync(conn, tx, ctx.BranchId);
            var l = await conn.QuerySingleOrDefaultAsync<Row>(Select + " WHERE l.id = @id AND l.branch_id = @b FOR UPDATE OF l", new { id, b = ctx.BranchId }, tx)
                    ?? throw DomainException.NotFound("Loan");
            if (l.Status != "ACTIVE") throw DomainException.Conflict("NOT_ACTIVE", "This loan is not running");
            var dues = DuesOf(l, day, closing);
            var pay = closing ? dues.Total : amount!.Value;
            if (!closing && pay >= dues.Total) throw new DomainException("USE_CLOSE", $"₹{pay:0.00} clears the loan; use Close loan");
            var split = GoldMath.Split(pay, dues);

            PostingLine source;
            if (via == "CASH") source = PostingLine.Dr(CashGl, pay, await LedgerService.DrawerAsync(conn, tx, ctx.UserId, ctx.BranchId));
            else
            {
                var sb = await conn.QuerySingleOrDefaultAsync<(string AccountNo, string Gl, decimal Balance, string Rules)?>(
                    """
                    SELECT s.account_no, s.control_gl_code, coalesce(ab.balance, 0), p.rules::text
                      FROM sub_account s JOIN product p ON p.id = s.product_id LEFT JOIN account_balance ab ON ab.sub_account_id = s.id
                     WHERE s.member_id = @m AND p.kind = 'SAVINGS' AND s.status = 'ACTIVE' ORDER BY s.id LIMIT 1
                    """, new { m = l.MemberId }, tx) ?? throw new DomainException("VALIDATION", "the member has no active savings account");
                var min = Accounts.SavingsRules.Parse(sb.Rules).MinBalance;
                if (sb.Balance - pay < min) throw new DomainException("MIN_BALANCE", $"Savings would fall to {sb.Balance - pay:0.00}; the minimum balance is {min:0.00}");
                source = PostingLine.Dr(sb.Gl, pay, sb.AccountNo);
            }
            var lines = new List<PostingLine> { source };
            lines.AddRange(CreditLines(l.AccountNo, split.Penal, split.Interest, split.Principal));
            var voucher = await LedgerService.PostAsync(conn, tx, ctx.BranchId, day, via == "CASH" ? VoucherTypes.Receipt : VoucherTypes.Transfer,
                closing ? "DL_CLOSE" : "DL_REPAY", closing ? $"Loan {l.AccountNo} closed; lien on {l.DepositAccountNo} released" : $"Loan {l.AccountNo} payment",
                key, ctx.UserId, lines);
            await ApplyAsync(conn, tx, l, split, day, voucher.Id, closing, "REPAID");
            await Audit.WriteAsync(conn, tx, ctx, closing ? "DL_CLOSED" : "DL_PAYMENT", "voucher", voucher.VoucherNo,
                new { AccountNo = l.AccountNo, amount = pay, principal = split.Principal, interest = split.Interest, penal = split.Penal });
            return new DlPayResult(voucher.Id, voucher.VoucherNo, split.Penal, split.Interest, split.Principal, l.Outstanding - split.Principal, closing);
        });
    }

    private static List<PostingLine> CreditLines(string loanNo, decimal penal, decimal interest, decimal principal)
    {
        var lines = new List<PostingLine>();
        if (penal > 0) lines.Add(PostingLine.Cr(PenalGl, penal));
        if (interest > 0) lines.Add(PostingLine.Cr(InterestGl, interest));
        if (principal > 0) lines.Add(PostingLine.Cr(LoanGl, principal, loanNo));
        return lines;
    }

    private static Task ApplyAsync(NpgsqlConnection conn, NpgsqlTransaction tx, Row l, GoldSplit split, DateOnly day, long voucherId, bool closing, string closedBy) =>
        conn.ExecuteAsync(
            """
            UPDATE dl_loan SET outstanding = outstanding - @principal, accrued_till = @day, interest_carry = @interestLeft, penal_carry = @penalLeft,
                   interest_paid = interest_paid + @interest, penal_paid = penal_paid + @penal,
                   status = CASE WHEN @closing THEN 'CLOSED' ELSE status END,
                   closed_on = CASE WHEN @closing THEN @day ELSE closed_on END,
                   closed_by = CASE WHEN @closing THEN @closedBy ELSE closed_by END,
                   close_voucher_id = CASE WHEN @closing THEN @v ELSE close_voucher_id END
             WHERE id = @id
            """, new
            {
                principal = split.Principal, day, interestLeft = closing ? 0 : split.InterestLeft, penalLeft = closing ? 0 : split.PenalLeft,
                interest = split.Interest, penal = split.Penal, closing, closedBy, v = voucherId, id = l.Id,
            }, tx);

    // ---------------- Settling from the deposit ----------------

    /// <summary>The running loan against a deposit, and what it would take to settle it today.</summary>
    public static async Task<DlLien?> LienAsync(NpgsqlConnection conn, RequestContext ctx, string depositAccountNo)
    {
        ctx.Require("member.view");
        var day = await DayAsync(conn, ctx.BranchId);
        var l = await conn.QuerySingleOrDefaultAsync<Row>(Select + " WHERE ds.account_no = @a AND l.status = 'ACTIVE'", new { a = depositAccountNo });
        return l is null ? null : new DlLien(l.Id, l.AccountNo, l.Outstanding, DuesOf(l, day, closing: true).Total, l.DueDate);
    }

    public sealed record Settlement(long LoanId, string LoanAccountNo, decimal Total, IReadOnlyList<PostingLine> Lines, GoldSplit Split);

    /// <summary>
    /// Called while a deposit is being closed: the loan against it, if any, is paid from the proceeds in the same voucher.
    /// The caller adds <see cref="Settlement.Lines"/>, pays the member the rest, then calls <see cref="SettledAsync"/>.
    /// </summary>
    public static async Task<Settlement?> SettleFromDepositAsync(NpgsqlConnection conn, NpgsqlTransaction tx, long depositSubId, DateOnly day, decimal proceeds)
    {
        var l = await conn.QuerySingleOrDefaultAsync<Row>(Select + " WHERE l.deposit_account_id = @d AND l.status = 'ACTIVE' FOR UPDATE OF l", new { d = depositSubId }, tx);
        if (l is null) return null;
        var dues = DuesOf(l, day, closing: true);
        if (dues.Total > proceeds)
            throw DomainException.Conflict("LOAN_EXCEEDS_DEPOSIT",
                $"Loan {l.AccountNo} needs ₹{dues.Total:0.00}, more than the ₹{proceeds:0.00} this deposit pays; collect the difference on the loan first");
        var split = GoldMath.Split(dues.Total, dues);
        return new Settlement(l.Id, l.AccountNo, dues.Total, CreditLines(l.AccountNo, split.Penal, split.Interest, split.Principal), split);
    }

    public static async Task SettledAsync(NpgsqlConnection conn, NpgsqlTransaction tx, RequestContext ctx, Settlement s, DateOnly day, long voucherId, string voucherNo)
    {
        var l = await conn.QuerySingleAsync<Row>(Select + " WHERE l.id = @id", new { id = s.LoanId }, tx);
        await ApplyAsync(conn, tx, l, s.Split, day, voucherId, closing: true, "DEPOSIT");
        await Audit.WriteAsync(conn, tx, ctx, "DL_CLOSED", "voucher", voucherNo,
            new { AccountNo = s.LoanAccountNo, amount = s.Total, from = l.DepositAccountNo, principal = s.Split.Principal, interest = s.Split.Interest });
    }

    // ---------------- Reading ----------------

    private sealed record TxnRow(long VoucherId, string VoucherNo, DateTime PostedAt, DateOnly BusinessDate, string EventCode, bool IsReversal, bool Reversed,
        decimal Loan, decimal Interest, decimal Penal, string? Narration, string By);

    public static async Task<DlView> GetAsync(NpgsqlConnection conn, RequestContext ctx, long id)
    {
        ctx.Require("member.view");
        var day = await DayAsync(conn, ctx.BranchId);
        var l = await conn.QuerySingleOrDefaultAsync<Row>(Select + " WHERE l.id = @id AND l.branch_id = @b", new { id, b = ctx.BranchId })
                ?? throw DomainException.NotFound("Loan");
        var txns = (await conn.QueryAsync<TxnRow>(
            """
            WITH acct AS (SELECT id FROM sub_account WHERE account_no = @a)
            SELECT v.id AS "VoucherId", v.voucher_no AS "VoucherNo", v.posted_at AS "PostedAt", v.business_date AS "BusinessDate",
                   v.event_code AS "EventCode", v.reverses_voucher_id IS NOT NULL AS "IsReversal",
                   EXISTS (SELECT 1 FROM voucher r WHERE r.reverses_voucher_id = v.id) AS "Reversed",
                   coalesce((SELECT sum(x.debit - x.credit) FROM voucher_line x, acct WHERE x.voucher_id = v.id AND x.sub_account_id = acct.id), 0) AS "Loan",
                   coalesce((SELECT sum(x.credit - x.debit) FROM voucher_line x WHERE x.voucher_id = v.id AND x.gl_code = '4105'), 0) AS "Interest",
                   coalesce((SELECT sum(x.credit - x.debit) FROM voucher_line x WHERE x.voucher_id = v.id AND x.gl_code = '4201'), 0) AS "Penal",
                   v.narration AS "Narration", coalesce(u.full_name, u.username) AS "By"
              FROM voucher v JOIN app_user u ON u.id = v.maker_id
             WHERE v.id IN (SELECT x.voucher_id FROM voucher_line x, acct WHERE x.sub_account_id = acct.id)
             ORDER BY v.posted_at, v.id
            """, new { a = l.AccountNo })).Select(r => new DlTxn(r.VoucherId, r.VoucherNo, new DateTimeOffset(DateTime.SpecifyKind(r.PostedAt, DateTimeKind.Utc)),
                r.BusinessDate, r.IsReversal ? "REVERSAL" : r.EventCode switch
                {
                    "DL_DISBURSE" => "DISBURSE", "DL_REPAY" => "PAYMENT", "DL_CLOSE" => "CLOSURE", "FD_CLOSE" or "FD_RENEW" or "RD_CLOSE" => "FROM_DEPOSIT", _ => r.EventCode,
                }, r.Loan, r.Interest, r.Penal, r.Narration, r.By, r.Reversed)).ToList();
        var active = l.Status == "ACTIVE";
        return new DlView(l.Id, l.AccountNo, l.Status, l.MemberId, l.MemberNo, l.MemberName, l.MemberNameKn, l.DepositAccountNo, l.DepositKind, l.DepositStatus,
            l.DepositBalance, l.DepositRate, l.Ltv, l.SanctionedOn, l.DueDate, l.Principal, l.Outstanding, l.Rate, l.PenalRate, l.InterestPaid, l.PenalPaid,
            l.DisburseTo, l.ClosedOn, l.ClosedBy, l.OpenVoucherId, l.OpenVoucherNo, l.CloseVoucherId, l.CloseVoucherNo, l.CreatedBy, day,
            active ? DuesOf(l, day, false) : null, active ? DuesOf(l, day, true) : null, txns);
    }

    public static async Task<DlList> ListAsync(NpgsqlConnection conn, RequestContext ctx, string? view, string? q)
    {
        ctx.Require("member.view");
        var day = await DayAsync(conn, ctx.BranchId);
        var rows = (await conn.QueryAsync<Row>(Select + " WHERE l.branch_id = @b ORDER BY l.id DESC", new { b = ctx.BranchId })).ToList();
        var items = rows.Select(l => new DlListItem(l.Id, l.AccountNo, l.MemberId, l.MemberNo, l.MemberName, l.MemberNameKn, l.DepositAccountNo, l.DepositKind,
            l.SanctionedOn, l.DueDate, l.Principal, l.Outstanding, l.Rate, l.Status, l.ClosedOn, l.ClosedBy)).ToList();
        var v = (view ?? "ACTIVE").ToUpperInvariant();
        var term = q?.Trim();
        var shown = items.Where(i => v switch
            {
                "OVERDUE" => i.Status == "ACTIVE" && i.DueDate < day,
                "CLOSED" => i.Status == "CLOSED",
                "ALL" => true,
                _ => i.Status == "ACTIVE",
            })
            .Where(i => string.IsNullOrEmpty(term) || i.AccountNo.Contains(term, StringComparison.OrdinalIgnoreCase) || i.MemberNo.Contains(term, StringComparison.OrdinalIgnoreCase)
                        || i.MemberName.Contains(term, StringComparison.OrdinalIgnoreCase) || i.DepositAccountNo.Contains(term, StringComparison.OrdinalIgnoreCase))
            .ToList();
        return new DlList(shown, shown.Count, shown.Sum(i => i.Outstanding), day, items.Count(i => i.Status == "ACTIVE"),
            items.Count(i => i.Status == "ACTIVE" && i.DueDate < day), items.Count(i => i.Status == "CLOSED"));
    }
}

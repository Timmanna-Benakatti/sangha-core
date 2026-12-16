using Dapper;
using Npgsql;
using Sangha.Core.Common;
using Sangha.Core.Data;
using Sangha.Core.Ledger;

namespace Sangha.Core.Deposits;

public sealed record FdScheme(string Code, string NameEn, string NameKn, int MinDays, int MaxDays, decimal Rate, decimal SeniorExtra,
    decimal WomenExtra, string InterestMode, decimal MinAmount, decimal? MaxAmount, decimal PrematurePenalty, int PrematureMinDays,
    bool IsActive, int Sort);

public sealed record FdQuoteInput(long MemberId, string SchemeCode, decimal Amount, int? Months, int? Days);
public sealed record FdQuote(string SchemeCode, decimal BaseRate, decimal Premium, string? PremiumKind, decimal Rate, string InterestMode,
    DateOnly OpenedOn, DateOnly MaturityDate, int TenureDays, decimal Principal, decimal TotalInterest, decimal MaturityAmount,
    decimal? PeriodicPayout, IReadOnlyList<PayoutPeriod> Schedule);

public sealed record FdOpenInput(long MemberId, string SchemeCode, decimal Amount, int? Months, int? Days, string Source,
    string? PayoutAccountNo, string IdempotencyKey);

public sealed record FdView(string AccountNo, long MemberId, string MemberNo, string MemberName, string? MemberNameKn, string? FatherOrSpouse,
    string SchemeCode, string SchemeNameEn, string SchemeNameKn, decimal Principal, decimal Rate, decimal Premium, string? PremiumKind,
    string InterestMode, DateOnly OpenedOn, int TenureDays, DateOnly MaturityDate, decimal MaturityAmount, string? PayoutAccountNo,
    DateOnly PaidTill, decimal InterestPaid, string Status, DateOnly? ClosedOn, string? ClosureType, string? RenewedFrom, string? RenewedTo,
    long? OpenVoucherId, string? OpenVoucherNo, long? CloseVoucherId, string? CloseVoucherNo, string BranchCode, decimal Balance,
    IReadOnlyList<PayoutPeriod> Schedule, string? OpenedBy, DateTimeOffset? OpenedAt, string? PaidVia, string? PaidFromAccountNo,
    IReadOnlyList<FdTxn> Transactions);

/// <summary>
/// One voucher in an FD's life. Principal is what went into (+) or out of (−) the FD; Interest is FD interest
/// paid (negative when interest paid earlier was taken back at an early closure). Via is the other side:
/// CASH, SB (savings) or FD (renewal), with that account's number.
/// </summary>
public sealed record FdTxn(long VoucherId, string VoucherNo, DateTimeOffset PostedAt, DateOnly BusinessDate, string Kind, decimal Principal,
    decimal Interest, string? Via, string? ViaAccountNo, string? Narration, string By, bool Reversed);

public sealed record FdListItem(string AccountNo, long MemberId, string MemberNo, string MemberName, string? MemberNameKn, string SchemeCode,
    string SchemeNameEn, string SchemeNameKn, decimal Principal, decimal Rate, string InterestMode, DateOnly OpenedOn, int TenureDays,
    DateOnly MaturityDate, decimal MaturityAmount, decimal InterestPaid, string Status, DateOnly? ClosedOn, string? ClosureType, string? OpenedBy,
    decimal? PaidAtClosure, string? PaidVia, string? PaidToAccountNo, string? ClosedBy);

/// <summary>Filters for the FD registers. From/To are the opening date, or the closing date for the closed views.</summary>
public sealed record FdListQuery(string? View = null, string? Q = null, long? MemberId = null, DateOnly? From = null, DateOnly? To = null,
    string? Scheme = null, string? Mode = null, long? OpenedBy = null, int? Days = null);

public sealed record FdMaker(long Id, string Name);

public sealed record FdListResult(IReadOnlyList<FdListItem> Items, int Count, decimal TotalPrincipal, decimal TotalMaturity, DateOnly BusinessDate,
    int Days, int Active, int MaturingSoon, int Matured, int Closed, decimal ActivePrincipal, int PayoutsDue, decimal PayoutsDueAmount,
    IReadOnlyList<FdMaker> Makers);

public sealed record FdPayoutLogItem(long VoucherId, string VoucherNo, DateOnly PaidOn, string Kind, string AccountNo, string MemberNo,
    string MemberName, string? MemberNameKn, decimal Amount, string? PaidTo, string PaidVia, string? Narration, string PaidBy, bool Reversed);

public sealed record FdPayoutLog(IReadOnlyList<FdPayoutLogItem> Items, DateOnly From, DateOnly To, int Count, decimal Total);

public sealed record FdClosureQuote(string AccountNo, string Type, DateOnly ClosingOn, int DaysHeld, decimal Principal, decimal RateApplied,
    string RateBasis, decimal InterestEarned, decimal InterestPaid, decimal InterestNow, decimal Payable, bool Allowed, string? Blocker);

public sealed record FdCloseInput(string To, string? RenewSchemeCode, int? RenewMonths, int? RenewDays, string IdempotencyKey);
public sealed record FdCloseResult(string AccountNo, long VoucherId, string VoucherNo, decimal Payable, string? NewAccountNo);
public sealed record FdPayoutDue(string AccountNo, string MemberNo, string MemberName, string InterestMode, string PayoutAccountNo, int Periods,
    DateOnly PeriodFrom, DateOnly PeriodTo, decimal Amount);
public sealed record FdPayoutRunResult(int Deposits, decimal Amount, IReadOnlyList<string> VoucherNos);

/// <summary>
/// Fixed deposits: the scheme card, opening (cash or from savings), the monthly/quarterly interest run,
/// and closure at maturity or early, with renewal. The FD account (under ledger 2102) holds the principal;
/// interest is an expense (5102) credited when paid out or at closure.
/// </summary>
public static class FdService
{
    private const string FdGl = "2102", InterestGl = "5102", CashGl = "3102";

    // ------------------------------------------------------------------ schemes

    public static async Task<IReadOnlyList<FdScheme>> SchemesAsync(NpgsqlConnection conn, NpgsqlTransaction? tx = null) =>
        (await conn.QueryAsync<FdScheme>(
            """
            SELECT code AS "Code", name_en AS "NameEn", name_kn AS "NameKn", min_days AS "MinDays", max_days AS "MaxDays", rate AS "Rate",
                   senior_extra AS "SeniorExtra", women_extra AS "WomenExtra", interest_mode AS "InterestMode", min_amount AS "MinAmount",
                   max_amount AS "MaxAmount", premature_penalty AS "PrematurePenalty", premature_min_days AS "PrematureMinDays",
                   is_active AS "IsActive", sort::int AS "Sort"
              FROM fd_scheme ORDER BY is_active DESC, sort, min_days
            """, transaction: tx)).ToList();

    public static async Task<FdScheme> SaveSchemeAsync(NpgsqlConnection conn, RequestContext ctx, string? code, FdScheme s)
    {
        ctx.Require("settings.edit");
        var errors = new List<string>();
        var newCode = (code ?? s.Code ?? "").Trim().ToUpperInvariant();
        if (!System.Text.RegularExpressions.Regex.IsMatch(newCode, "^[A-Z0-9]{2,10}$")) errors.Add("code must be 2 to 10 capital letters or digits");
        if (string.IsNullOrWhiteSpace(s.NameEn) || string.IsNullOrWhiteSpace(s.NameKn)) errors.Add("names are required");
        if (s.MinDays < 7 || s.MaxDays > 3660 || s.MaxDays < s.MinDays) errors.Add("tenure must be 7 days to 10 years, minimum not above maximum");
        if (s.Rate is <= 0 or >= 30) errors.Add("rate must be between 0 and 30");
        if (s.SeniorExtra is < 0 or > 3 || s.WomenExtra is < 0 or > 3) errors.Add("extra rates must be 0 to 3");
        if (s.InterestMode is not ("CUMULATIVE" or "MONTHLY" or "QUARTERLY")) errors.Add("interest mode must be CUMULATIVE, MONTHLY or QUARTERLY");
        if (s.InterestMode == "MONTHLY" && s.MinDays < 31 || s.InterestMode == "QUARTERLY" && s.MinDays < 92) errors.Add("tenure is shorter than one payout period");
        if (s.MinAmount <= 0 || s.MaxAmount is { } mx && mx < s.MinAmount) errors.Add("amounts: minimum above zero, maximum not below minimum");
        if (s.PrematurePenalty is < 0 or > 5 || s.PrematureMinDays < 0) errors.Add("early closure terms are out of range");
        if (errors.Count > 0) throw new DomainException("VALIDATION", string.Join("; ", errors));

        await conn.InTransactionAsync(async tx =>
        {
            var before = (await SchemesAsync(conn, tx)).FirstOrDefault(x => x.Code == newCode);
            if (code is null && before is not null) throw DomainException.Conflict("SCHEME_EXISTS", "A scheme with this code already exists");
            if (code is not null && before is null) throw DomainException.NotFound("Scheme");
            await conn.ExecuteAsync(
                """
                INSERT INTO fd_scheme (code, name_en, name_kn, min_days, max_days, rate, senior_extra, women_extra, interest_mode, min_amount,
                                       max_amount, premature_penalty, premature_min_days, is_active, sort)
                VALUES (@Code, @NameEn, @NameKn, @MinDays, @MaxDays, @Rate, @SeniorExtra, @WomenExtra, @InterestMode, @MinAmount,
                        @MaxAmount, @PrematurePenalty, @PrematureMinDays, @IsActive, @Sort)
                ON CONFLICT (code) DO UPDATE SET name_en = EXCLUDED.name_en, name_kn = EXCLUDED.name_kn, min_days = EXCLUDED.min_days,
                    max_days = EXCLUDED.max_days, rate = EXCLUDED.rate, senior_extra = EXCLUDED.senior_extra, women_extra = EXCLUDED.women_extra,
                    interest_mode = EXCLUDED.interest_mode, min_amount = EXCLUDED.min_amount, max_amount = EXCLUDED.max_amount,
                    premature_penalty = EXCLUDED.premature_penalty, premature_min_days = EXCLUDED.premature_min_days,
                    is_active = EXCLUDED.is_active, sort = EXCLUDED.sort
                """, s with { Code = newCode, NameEn = s.NameEn.Trim(), NameKn = s.NameKn.Trim(), Sort = (short)Math.Clamp(s.Sort, 0, 999) }, tx);
            await Audit.WriteAsync(conn, tx, ctx, "SETTING_CHANGED", "fd_scheme", newCode, new
            {
                section = "FD_SCHEME", target = $"{s.NameEn.Trim()} ({newCode})",
                before = before is null ? null : (object)new { rate = before.Rate, before.SeniorExtra, active = before.IsActive },
                after = new { rate = s.Rate, s.SeniorExtra, active = s.IsActive },
            });
            return 0;
        });
        return (await SchemesAsync(conn)).First(x => x.Code == newCode);
    }

    // ------------------------------------------------------------------ quote and open

    public static async Task<FdQuote> QuoteAsync(NpgsqlConnection conn, RequestContext ctx, FdQuoteInput req)
    {
        ctx.Require("member.view");
        var day = await DayAsync(conn, null, ctx);
        return await BuildQuoteAsync(conn, null, req, day);
    }

    private static async Task<FdQuote> BuildQuoteAsync(NpgsqlConnection conn, NpgsqlTransaction? tx, FdQuoteInput req, DateOnly day)
    {
        var scheme = (await SchemesAsync(conn, tx)).FirstOrDefault(s => s.Code == req.SchemeCode && s.IsActive)
                     ?? throw new DomainException("VALIDATION", "choose an active scheme");
        var member = await conn.QuerySingleOrDefaultAsync<(string? Gender, DateOnly? Dob)>(
            "SELECT gender, date_of_birth FROM member WHERE id = @id", new { id = req.MemberId }, tx);
        if (req.Amount <= 0 || decimal.Round(req.Amount, 2) != req.Amount) throw new DomainException("INVALID_AMOUNT", "Enter an amount above zero with at most two decimals");
        if (req.Amount < scheme.MinAmount) throw new DomainException("VALIDATION", $"the minimum for this scheme is {scheme.MinAmount:0.00}");
        if (scheme.MaxAmount is { } max && req.Amount > max) throw new DomainException("VALIDATION", $"the maximum for this scheme is {max:0.00}");

        int? months = req.Months, days = req.Days;
        if (scheme.MinDays == scheme.MaxDays) { months = null; days = scheme.MinDays; }
        if (months is null && days is null) throw new DomainException("VALIDATION", "choose the period");
        var maturity = FdMath.Maturity(day, months, days);
        var tenure = maturity.DayNumber - day.DayNumber;
        if (tenure < scheme.MinDays || tenure > scheme.MaxDays)
            throw new DomainException("VALIDATION", $"this scheme is for {scheme.MinDays} to {scheme.MaxDays} days; {tenure} days chosen");

        // Premiums do not add up: a senior woman gets the senior premium
        var senior = member.Dob is { } dob && FdMath.AgeOn(dob, day) >= 60;
        var (premium, kind) = senior && scheme.SeniorExtra > 0 ? (scheme.SeniorExtra, "SENIOR")
            : member.Gender == "F" && scheme.WomenExtra > 0 ? (scheme.WomenExtra, "WOMEN") : (0m, (string?)null);
        var rate = scheme.Rate + premium;
        var schedule = scheme.InterestMode == "CUMULATIVE" ? Array.Empty<PayoutPeriod>() : FdMath.PayoutSchedule(req.Amount, rate, scheme.InterestMode, day, maturity);
        var interest = FdMath.ContractInterest(req.Amount, rate, scheme.InterestMode, day, maturity);
        return new FdQuote(scheme.Code, scheme.Rate, premium, kind, rate, scheme.InterestMode, day, maturity, tenure, req.Amount, interest,
            scheme.InterestMode == "CUMULATIVE" ? req.Amount + interest : req.Amount,
            schedule.Count > 0 ? schedule[0].Interest : null, schedule);
    }

    public static async Task<FdView> OpenAsync(NpgsqlConnection conn, RequestContext ctx, FdOpenInput req)
    {
        ctx.Require("txn.post");
        if (string.IsNullOrWhiteSpace(req.IdempotencyKey)) throw new DomainException("VALIDATION", "idempotencyKey is required");
        var accountNo = await conn.InTransactionAsync(async tx =>
        {
            var existing = await conn.QuerySingleOrDefaultAsync<string>(
                """
                SELECT s.account_no FROM fd_account f JOIN sub_account s ON s.id = f.sub_account_id JOIN voucher v ON v.id = f.open_voucher_id
                 WHERE v.idempotency_key = @k
                """, new { k = req.IdempotencyKey }, tx);
            if (existing is not null) return existing;

            var day = await LedgerService.OpenDayAsync(conn, tx, ctx.BranchId);
            var member = await conn.QuerySingleOrDefaultAsync<(long Id, string NameEn, string Status, short Branch)>(
                "SELECT id, name_en, status, home_branch_id FROM member WHERE id = @id FOR UPDATE", new { id = req.MemberId }, tx);
            if (member.NameEn is null) throw DomainException.NotFound("Member");
            if (member.Status != "ACTIVE") throw DomainException.Conflict("MEMBER_NOT_ACTIVE", "This member is not active");
            if (member.Branch != ctx.BranchId) throw new DomainException("OTHER_BRANCH_MEMBER", "Open the FD at the member's home branch");
            if (await conn.ExecuteScalarAsync<bool>(
                    "SELECT EXISTS (SELECT 1 FROM txn_request WHERE kind = 'MEMBER_CLOSURE' AND status = 'PENDING' AND (payload->>'memberId')::bigint = @id)",
                    new { id = member.Id }, tx))
                throw DomainException.Conflict("CLOSURE_PENDING", "A membership closure is waiting for approval");

            var quote = await BuildQuoteAsync(conn, tx, new FdQuoteInput(req.MemberId, req.SchemeCode, req.Amount, req.Months, req.Days), day);
            var sb = await MemberSavingsAsync(conn, tx, member.Id, req.PayoutAccountNo);
            if (quote.InterestMode != "CUMULATIVE" && sb is null)
                throw new DomainException("VALIDATION", "monthly and quarterly interest is paid into the member's savings account; open one first");

            PostingLine source;
            switch (req.Source)
            {
                case "CASH":
                    source = PostingLine.Dr(CashGl, req.Amount, await LedgerService.DrawerAsync(conn, tx, ctx.UserId, ctx.BranchId));
                    break;
                case "SB":
                    if (sb is null) throw new DomainException("VALIDATION", "the member has no active savings account");
                    if (sb.Value.Balance - req.Amount < sb.Value.MinBalance)
                        throw new DomainException("MIN_BALANCE", $"Savings would fall to {sb.Value.Balance - req.Amount:0.00}; the minimum balance is {sb.Value.MinBalance:0.00}");
                    source = PostingLine.Dr(sb.Value.Gl, req.Amount, sb.Value.AccountNo);
                    break;
                default:
                    throw new DomainException("VALIDATION", "choose cash or the member's savings account");
            }

            var product = await FdProductAsync(conn, tx);
            var subId = await conn.ExecuteScalarAsync<long>(
                """
                INSERT INTO sub_account (account_no, branch_id, owner_type, member_id, product_id, owner_name, control_gl_code, opened_on)
                VALUES (next_account_no(@prefix, @b), @b, 'MEMBER', @memberId, @productId, @owner, @gl, @day) RETURNING id
                """, new { prefix = product.Prefix, b = ctx.BranchId, memberId = member.Id, productId = product.Id, owner = member.NameEn, gl = FdGl, day }, tx);
            var fdNo = await conn.ExecuteScalarAsync<string>("SELECT account_no FROM sub_account WHERE id = @subId", new { subId }, tx);

            var voucher = await LedgerService.PostAsync(conn, tx, ctx.BranchId, day, VoucherTypes.Receipt, "FD_OPEN",
                $"FD {fdNo} opened: {quote.SchemeCode}, {quote.TenureDays} days at {quote.Rate:0.00}%", req.IdempotencyKey, ctx.UserId,
                [source, PostingLine.Cr(FdGl, req.Amount, fdNo)]);
            await InsertFdAsync(conn, tx, subId, member.Id, quote, sb?.Id, voucher.Id, null);
            await Audit.WriteAsync(conn, tx, ctx, "FD_OPENED", "voucher", voucher.VoucherNo,
                new { AccountNo = fdNo, amount = req.Amount, rate = quote.Rate, maturity = quote.MaturityDate.ToString("dd-MM-yyyy") });
            return fdNo!;
        });
        return await GetAsync(conn, ctx, accountNo);
    }

    private static Task InsertFdAsync(NpgsqlConnection conn, NpgsqlTransaction tx, long subId, long memberId, FdQuote q, long? payoutId, long voucherId, long? renewedFrom) =>
        conn.ExecuteAsync(
            """
            INSERT INTO fd_account (sub_account_id, scheme_code, member_id, principal, rate, premium, premium_kind, interest_mode, opened_on,
                                    tenure_days, maturity_date, maturity_amount, payout_account_id, paid_till, open_voucher_id, renewed_from_id)
            VALUES (@subId, @scheme, @memberId, @principal, @rate, @premium, @kind, @mode, @opened, @tenure, @maturity, @maturityAmount,
                    @payoutId, @opened, @voucherId, @renewedFrom)
            """, new
            {
                subId, scheme = q.SchemeCode, memberId, principal = q.Principal, rate = q.Rate, premium = q.Premium, kind = q.PremiumKind,
                mode = q.InterestMode, opened = q.OpenedOn, tenure = q.TenureDays, maturity = q.MaturityDate, maturityAmount = q.MaturityAmount,
                payoutId = q.InterestMode == "CUMULATIVE" ? (long?)null : payoutId, voucherId, renewedFrom,
            }, tx);

    // ------------------------------------------------------------------ reading

    public static async Task<FdView> GetAsync(NpgsqlConnection conn, RequestContext ctx, string accountNo, NpgsqlTransaction? tx = null)
    {
        ctx.Require("member.view");
        var r = await conn.QuerySingleOrDefaultAsync<FdRow>(Select + " WHERE s.account_no = @accountNo", new { accountNo }, tx)
                ?? throw DomainException.NotFound("Fixed deposit");
        var schedule = r.InterestMode == "CUMULATIVE" ? Array.Empty<PayoutPeriod>() : FdMath.PayoutSchedule(r.Principal, r.Rate, r.InterestMode, r.OpenedOn, r.MaturityDate);
        var txns = await TransactionsAsync(conn, accountNo, tx);
        var open = txns.FirstOrDefault(x => x.VoucherId == r.OpenVoucherId);
        return new FdView(r.AccountNo, r.MemberId, r.MemberNo, r.MemberName, r.MemberNameKn, r.FatherOrSpouse, r.SchemeCode, r.SchemeNameEn,
            r.SchemeNameKn, r.Principal, r.Rate, r.Premium, r.PremiumKind, r.InterestMode, r.OpenedOn, r.TenureDays, r.MaturityDate,
            r.MaturityAmount, r.PayoutAccountNo, r.PaidTill, r.InterestPaid, r.Status, r.ClosedOn, r.ClosureType, r.RenewedFrom, r.RenewedTo,
            r.OpenVoucherId, r.OpenVoucherNo, r.CloseVoucherId, r.CloseVoucherNo, r.BranchCode, r.Balance, schedule,
            open?.By, open?.PostedAt, open?.Via, open?.ViaAccountNo, txns);
    }

    private sealed record TxnRow(long VoucherId, string VoucherNo, DateTime PostedAt, DateOnly BusinessDate, string EventCode, bool IsReversal,
        bool Reversed, decimal Principal, decimal Interest, string? OtherAccountNo, string? OtherGl, string? Narration, string By);

    /// <summary>The vouchers that touched this FD, plus the periodic interest vouchers paid for it into savings.</summary>
    private static async Task<List<FdTxn>> TransactionsAsync(NpgsqlConnection conn, string accountNo, NpgsqlTransaction? tx)
    {
        var rows = await conn.QueryAsync<TxnRow>(
            """
            WITH fd AS (SELECT id, branch_id FROM sub_account WHERE account_no = @accountNo),
            ids AS (
                SELECT l.voucher_id AS id FROM voucher_line l, fd WHERE l.sub_account_id = fd.id
                UNION
                SELECT v.id FROM voucher v, fd WHERE v.branch_id = fd.branch_id AND v.event_code = 'FD_INTEREST' AND v.idempotency_key LIKE @key
                UNION  -- reversals of the interest vouchers
                SELECT r.id FROM voucher r JOIN voucher v ON v.id = r.reverses_voucher_id, fd
                 WHERE v.branch_id = fd.branch_id AND v.event_code = 'FD_INTEREST' AND v.idempotency_key LIKE @key
            )
            SELECT v.id AS "VoucherId", v.voucher_no AS "VoucherNo", v.posted_at AS "PostedAt", v.business_date AS "BusinessDate",
                   v.event_code AS "EventCode", v.reverses_voucher_id IS NOT NULL AS "IsReversal",
                   EXISTS (SELECT 1 FROM voucher r WHERE r.reverses_voucher_id = v.id) AS "Reversed",
                   coalesce((SELECT sum(l.credit - l.debit) FROM voucher_line l, fd WHERE l.voucher_id = v.id AND l.sub_account_id = fd.id), 0) AS "Principal",
                   coalesce((SELECT sum(l.debit - l.credit) FROM voucher_line l WHERE l.voucher_id = v.id AND l.gl_code = @gl), 0) AS "Interest",
                   o.account_no AS "OtherAccountNo", o.control_gl_code AS "OtherGl", v.narration AS "Narration", u.full_name AS "By"
              FROM voucher v
              JOIN app_user u ON u.id = v.maker_id
              LEFT JOIN LATERAL (
                  SELECT os.account_no, os.control_gl_code FROM voucher_line l JOIN sub_account os ON os.id = l.sub_account_id, fd
                   WHERE l.voucher_id = v.id AND l.sub_account_id <> fd.id AND l.gl_code <> @gl ORDER BY l.line_no LIMIT 1) o ON true
             WHERE v.id IN (SELECT id FROM ids)
             ORDER BY v.posted_at, v.id
            """, new { accountNo, key = $"FDINT-{accountNo}-%", gl = InterestGl }, tx);
        return rows.Select(r => new FdTxn(r.VoucherId, r.VoucherNo, new DateTimeOffset(DateTime.SpecifyKind(r.PostedAt, DateTimeKind.Utc)), r.BusinessDate,
            r.IsReversal ? "REVERSAL" : r.EventCode switch
            {
                "FD_OPEN" => "DEPOSIT",
                "FD_INTEREST" => "INTEREST",
                "FD_CLOSE" => "CLOSURE",
                // A renewal voucher closes one FD and opens the next: which it is depends on this FD's side
                "FD_RENEW" => r.Principal > 0 ? "DEPOSIT" : "RENEWAL",
                _ => r.EventCode,
            },
            r.Principal, r.Interest,
            r.OtherGl is null ? null : r.OtherGl == CashGl ? "CASH" : r.OtherGl == FdGl ? "FD" : "SB",
            r.OtherGl == CashGl ? null : r.OtherAccountNo, r.Narration, r.By, r.Reversed)).ToList();
    }

    /// <summary>Views of the FD register.</summary>
    public static readonly string[] Views = ["ACTIVE", "RUNNING", "SOON", "MATURED", "CLOSED", "PREMATURE", "PAID", "ALL"];

    public static async Task<FdListResult> ListAsync(NpgsqlConnection conn, RequestContext ctx, FdListQuery query)
    {
        ctx.Require("member.view");
        var day = await DayAsync(conn, null, ctx);
        var days = Math.Clamp(query.Days ?? 30, 1, 365);
        var soon = day.AddDays(days);
        var view = (query.View ?? "ACTIVE").ToUpperInvariant();
        var closedView = view is "CLOSED" or "PREMATURE" or "PAID";
        var filter = view switch
        {
            "RUNNING" => "f.status = 'ACTIVE' AND f.maturity_date > @day",              // still running: can be closed early
            "SOON" => "f.status = 'ACTIVE' AND f.maturity_date > @day AND f.maturity_date <= @soon",
            "MATURED" => "f.status = 'ACTIVE' AND f.maturity_date <= @day",             // matured, waiting to be paid
            "CLOSED" => "f.status = 'CLOSED'",
            "PREMATURE" => "f.status = 'CLOSED' AND f.closure_type = 'PREMATURE'",
            "PAID" => "f.status = 'CLOSED' AND f.closure_type = 'MATURITY'",            // paid or renewed at maturity
            "ALL" => "true",
            _ => "f.status = 'ACTIVE'",
        };
        var dateCol = closedView ? "f.closed_on" : "f.opened_on";
        var order = view switch
        {
            "SOON" or "MATURED" => "f.maturity_date, s.account_no",
            "CLOSED" or "PREMATURE" or "PAID" => "f.closed_on DESC, s.account_no DESC",
            _ => "f.opened_on DESC, s.account_no DESC",
        };
        var term = (query.Q ?? "").Trim();
        var items = (await conn.QueryAsync<FdListItem>(
            $"""
            SELECT s.account_no AS "AccountNo", m.id AS "MemberId", m.member_no AS "MemberNo", m.name_en AS "MemberName", m.name_kn AS "MemberNameKn",
                   f.scheme_code AS "SchemeCode", sc.name_en AS "SchemeNameEn", sc.name_kn AS "SchemeNameKn", f.principal AS "Principal",
                   f.rate AS "Rate", f.interest_mode AS "InterestMode", f.opened_on AS "OpenedOn", f.tenure_days AS "TenureDays",
                   f.maturity_date AS "MaturityDate", f.maturity_amount AS "MaturityAmount", f.interest_paid AS "InterestPaid",
                   f.status AS "Status", f.closed_on AS "ClosedOn", f.closure_type AS "ClosureType", u.full_name AS "OpenedBy",
                   -- What the closing voucher paid out: the deposit taken out of the FD plus the interest settled then
                   CASE WHEN f.close_voucher_id IS NOT NULL THEN
                     (SELECT coalesce(sum(l.debit - l.credit), 0) FROM voucher_line l WHERE l.voucher_id = f.close_voucher_id AND l.sub_account_id = s.id)
                     + (SELECT coalesce(sum(l.debit - l.credit), 0) FROM voucher_line l WHERE l.voucher_id = f.close_voucher_id AND l.gl_code = @interestGl)
                   END AS "PaidAtClosure",
                   CASE WHEN pt.control_gl_code IS NULL THEN NULL WHEN pt.control_gl_code = @cashGl THEN 'CASH'
                        WHEN pt.control_gl_code = @fdGl THEN 'FD' ELSE 'SB' END AS "PaidVia",
                   CASE WHEN pt.control_gl_code = @cashGl THEN NULL ELSE pt.account_no END AS "PaidToAccountNo",
                   cu.full_name AS "ClosedBy"
              FROM fd_account f JOIN sub_account s ON s.id = f.sub_account_id JOIN member m ON m.id = f.member_id
              JOIN fd_scheme sc ON sc.code = f.scheme_code
              LEFT JOIN voucher ov ON ov.id = f.open_voucher_id LEFT JOIN app_user u ON u.id = ov.maker_id
              LEFT JOIN voucher cv ON cv.id = f.close_voucher_id LEFT JOIN app_user cu ON cu.id = cv.maker_id
              LEFT JOIN LATERAL (
                  SELECT ps.account_no, ps.control_gl_code FROM voucher_line l JOIN sub_account ps ON ps.id = l.sub_account_id
                   WHERE l.voucher_id = f.close_voucher_id AND l.credit > 0 AND l.sub_account_id <> s.id AND l.gl_code <> @interestGl
                   ORDER BY l.line_no LIMIT 1) pt ON f.close_voucher_id IS NOT NULL
             WHERE s.branch_id = @b AND {filter}
               AND (@memberId::bigint IS NULL OR f.member_id = @memberId::bigint)
               AND (@from::date IS NULL OR {dateCol} >= @from::date)
               AND (@to::date IS NULL OR {dateCol} <= @to::date)
               AND (@scheme::text IS NULL OR f.scheme_code = @scheme::text)
               AND (@mode::text IS NULL OR f.interest_mode = @mode::text)
               AND (@openedBy::bigint IS NULL OR ov.maker_id = @openedBy::bigint)
               AND (@term = '' OR s.account_no ILIKE @like OR m.member_no ILIKE @like OR m.name_en ILIKE @like
                    OR coalesce(m.name_kn, '') ILIKE @like OR m.phone = @term OR m.old_account_no = @term)
             ORDER BY {order}
             LIMIT 5000
            """, new
            {
                b = ctx.BranchId, day, soon, memberId = query.MemberId, from = query.From, to = query.To,
                scheme = Blank(query.Scheme), mode = Blank(query.Mode), openedBy = query.OpenedBy, term, like = $"%{term}%",
                interestGl = InterestGl, cashGl = CashGl, fdGl = FdGl,
            })).ToList();
        var counts = await conn.QuerySingleAsync<(int Active, int Soon, int Matured, int Closed, decimal Principal)>(
            """
            SELECT count(*) FILTER (WHERE f.status = 'ACTIVE')::int,
                   count(*) FILTER (WHERE f.status = 'ACTIVE' AND f.maturity_date > @day AND f.maturity_date <= @soon)::int,
                   count(*) FILTER (WHERE f.status = 'ACTIVE' AND f.maturity_date <= @day)::int,
                   count(*) FILTER (WHERE f.status = 'CLOSED')::int,
                   coalesce(sum(f.principal) FILTER (WHERE f.status = 'ACTIVE'), 0)
              FROM fd_account f JOIN sub_account s ON s.id = f.sub_account_id WHERE s.branch_id = @b
            """, new { b = ctx.BranchId, day, soon });
        var makers = (await conn.QueryAsync<FdMaker>(
            """
            SELECT DISTINCT u.id AS "Id", u.full_name AS "Name"
              FROM fd_account f JOIN sub_account s ON s.id = f.sub_account_id
              JOIN voucher v ON v.id = f.open_voucher_id JOIN app_user u ON u.id = v.maker_id
             WHERE s.branch_id = @b ORDER BY 2
            """, new { b = ctx.BranchId })).ToList();
        var due = await DuePayoutsAsync(conn, null, ctx.BranchId, day);
        return new FdListResult(items, items.Count, items.Sum(i => i.Principal), items.Sum(i => i.MaturityAmount), day, days,
            counts.Active, counts.Soon, counts.Matured, counts.Closed, counts.Principal, due.Count, due.Sum(d => d.Amount), makers);
    }

    private static string? Blank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim().ToUpperInvariant();

    /// <summary>
    /// Every FD interest payment: the monthly/quarterly payouts into savings, and the interest settled when an FD
    /// was closed (at maturity, early, or renewed). Read from the vouchers, so it always matches the books.
    /// </summary>
    public static async Task<FdPayoutLog> PayoutLogAsync(NpgsqlConnection conn, RequestContext ctx, DateOnly? from, DateOnly? to, string? kind, string? q)
    {
        ctx.Require("member.view");
        var day = await DayAsync(conn, null, ctx);
        var t = to ?? day;
        var f = from ?? new DateOnly(t.Year, t.Month, 1);
        if (f > t) throw new DomainException("VALIDATION", "the from date is after the to date");
        var term = (q ?? "").Trim();
        var items = (await conn.QueryAsync<FdPayoutLogItem>(
            """
            WITH v AS (
                SELECT v.id, v.voucher_no, v.business_date, v.event_code, v.narration, v.maker_id,
                       CASE WHEN v.event_code = 'FD_INTEREST' THEN regexp_replace(v.idempotency_key, '^FDINT-(.*)-[0-9]{8}$', '\1') END AS fd_no
                  FROM voucher v
                 WHERE v.branch_id = @b AND v.business_date BETWEEN @f AND @t AND v.event_code IN ('FD_INTEREST', 'FD_CLOSE', 'FD_RENEW')
            ), rows AS (
                SELECT v.id AS "VoucherId", v.voucher_no AS "VoucherNo", v.business_date AS "PaidOn",
                       CASE WHEN v.event_code = 'FD_INTEREST' THEN 'PERIODIC' WHEN v.event_code = 'FD_RENEW' THEN 'RENEWAL' ELSE fa.closure_type END AS "Kind",
                       s.account_no AS "AccountNo", m.member_no AS "MemberNo", m.name_en AS "MemberName", m.name_kn AS "MemberNameKn",
                       (SELECT coalesce(sum(l.debit - l.credit), 0) FROM voucher_line l WHERE l.voucher_id = v.id AND l.gl_code = @gl) AS "Amount",
                       pt.account_no AS "PaidTo",
                       CASE pt.control_gl_code WHEN @cash THEN 'CASH' WHEN @fdGl THEN 'FD' ELSE 'SB' END AS "PaidVia",
                       v.narration AS "Narration", u.full_name AS "PaidBy",
                       EXISTS (SELECT 1 FROM voucher r WHERE r.reverses_voucher_id = v.id) AS "Reversed"
                  FROM v
                  LEFT JOIN sub_account fx ON fx.account_no = v.fd_no
                  JOIN fd_account fa ON fa.sub_account_id = coalesce(fx.id, (SELECT c.sub_account_id FROM fd_account c WHERE c.close_voucher_id = v.id))
                  JOIN sub_account s ON s.id = fa.sub_account_id
                  JOIN member m ON m.id = fa.member_id
                  JOIN app_user u ON u.id = v.maker_id
                  LEFT JOIN LATERAL (
                      SELECT ps.account_no, ps.control_gl_code FROM voucher_line l JOIN sub_account ps ON ps.id = l.sub_account_id
                       WHERE l.voucher_id = v.id AND l.credit > 0 AND l.gl_code <> @gl ORDER BY l.line_no LIMIT 1) pt ON true
            )
            SELECT * FROM rows
             WHERE "Amount" <> 0
               AND (@kind::text IS NULL OR "Kind" = @kind::text)
               AND (@term = '' OR "AccountNo" ILIKE @like OR "MemberNo" ILIKE @like OR "MemberName" ILIKE @like OR "VoucherNo" ILIKE @like)
             ORDER BY "PaidOn" DESC, "VoucherId" DESC
             LIMIT 5000
            """, new { b = ctx.BranchId, f, t, gl = InterestGl, cash = CashGl, fdGl = FdGl, kind = Blank(kind), term, like = $"%{term}%" })).ToList();
        return new FdPayoutLog(items, f, t, items.Count, items.Where(i => !i.Reversed).Sum(i => i.Amount));
    }

    // ------------------------------------------------------------------ interest payouts

    public static async Task<IReadOnlyList<FdPayoutDue>> PayoutsDueAsync(NpgsqlConnection conn, RequestContext ctx)
    {
        ctx.Require("member.view");
        return await DuePayoutsAsync(conn, null, ctx.BranchId, await DayAsync(conn, null, ctx));
    }

    private static async Task<List<FdPayoutDue>> DuePayoutsAsync(NpgsqlConnection conn, NpgsqlTransaction? tx, short branchId, DateOnly day)
    {
        var rows = await conn.QueryAsync<FdRow>(Select + " WHERE s.branch_id = @b AND f.status = 'ACTIVE' AND f.interest_mode <> 'CUMULATIVE' AND f.paid_till < @day",
            new { b = branchId, day }, tx);
        var due = new List<FdPayoutDue>();
        foreach (var r in rows)
        {
            var periods = FdMath.PayoutSchedule(r.Principal, r.Rate, r.InterestMode, r.OpenedOn, r.MaturityDate)
                .Where(p => p.To > r.PaidTill && p.To <= day && p.To < r.MaturityDate).ToList(); // the last period is paid at closure
            if (periods.Count > 0) due.Add(new FdPayoutDue(r.AccountNo, r.MemberNo, r.MemberName, r.InterestMode, r.PayoutAccountNo!, periods.Count,
                periods[0].From, periods.Max(p => p.To), periods.Sum(p => p.Interest)));
        }
        return due;
    }

    /// <summary>Pays every monthly/quarterly interest that has fallen due into the members' savings accounts, one voucher per FD.</summary>
    public static async Task<FdPayoutRunResult> RunPayoutsAsync(NpgsqlConnection conn, RequestContext ctx)
    {
        ctx.Require("txn.approve");
        return await conn.InTransactionAsync(async tx =>
        {
            var day = await LedgerService.OpenDayAsync(conn, tx, ctx.BranchId);
            await conn.ExecuteAsync("SELECT pg_advisory_xact_lock(hashtext('fd_payout_run'), @b)", new { b = (int)ctx.BranchId }, tx);
            var rows = await conn.QueryAsync<FdRow>(Select + " WHERE s.branch_id = @b AND f.status = 'ACTIVE' AND f.interest_mode <> 'CUMULATIVE' AND f.paid_till < @day FOR UPDATE OF f",
                new { b = ctx.BranchId, day }, tx);
            var vouchers = new List<string>();
            decimal total = 0;
            foreach (var r in rows)
            {
                var periods = FdMath.PayoutSchedule(r.Principal, r.Rate, r.InterestMode, r.OpenedOn, r.MaturityDate)
                    .Where(p => p.To > r.PaidTill && p.To <= day && p.To < r.MaturityDate).ToList();
                if (periods.Count == 0) continue;
                var amount = periods.Sum(p => p.Interest);
                var till = periods.Max(p => p.To);
                var sbGl = await conn.ExecuteScalarAsync<string>("SELECT control_gl_code FROM sub_account WHERE account_no = @a", new { a = r.PayoutAccountNo }, tx);
                var v = await LedgerService.PostAsync(conn, tx, ctx.BranchId, day, VoucherTypes.Transfer, "FD_INTEREST",
                    $"FD {r.AccountNo} interest {periods[0].From:dd-MM-yyyy} to {till:dd-MM-yyyy}", $"FDINT-{r.AccountNo}-{till:yyyyMMdd}", ctx.UserId,
                    [PostingLine.Dr(InterestGl, amount), PostingLine.Cr(sbGl!, amount, r.PayoutAccountNo)]);
                await conn.ExecuteAsync(
                    "UPDATE fd_account SET paid_till = @till, interest_paid = interest_paid + @amount WHERE sub_account_id = (SELECT id FROM sub_account WHERE account_no = @a)",
                    new { till, amount, a = r.AccountNo }, tx);
                vouchers.Add(v.VoucherNo);
                total += amount;
            }
            if (vouchers.Count > 0)
                await Audit.WriteAsync(conn, tx, ctx, "FD_INTEREST_PAID", "branch", ctx.BranchCode, new { rows = vouchers.Count, amount = total });
            return new FdPayoutRunResult(vouchers.Count, total, vouchers);
        });
    }

    // ------------------------------------------------------------------ closure

    public static async Task<FdClosureQuote> ClosureQuoteAsync(NpgsqlConnection conn, RequestContext ctx, string accountNo)
    {
        ctx.Require("member.view");
        var day = await DayAsync(conn, null, ctx);
        var r = await conn.QuerySingleOrDefaultAsync<FdRow>(Select + " WHERE s.account_no = @accountNo", new { accountNo })
                ?? throw DomainException.NotFound("Fixed deposit");
        return await ComputeClosureAsync(conn, null, ctx, r, day);
    }

    private static async Task<FdClosureQuote> ComputeClosureAsync(NpgsqlConnection conn, NpgsqlTransaction? tx, RequestContext ctx, FdRow r, DateOnly day)
    {
        if (r.Status != "ACTIVE")
            return new FdClosureQuote(r.AccountNo, "CLOSED", day, 0, r.Principal, 0, "", 0, r.InterestPaid, 0, 0, false, "this FD is already closed");
        var held = day.DayNumber - r.OpenedOn.DayNumber;
        var sbRate = await conn.ExecuteScalarAsync<decimal?>(
            """
            SELECT r.rate FROM product_rate r JOIN product p ON p.id = r.product_id
             WHERE p.kind = 'SAVINGS' AND r.effective_from <= @day ORDER BY r.effective_from DESC LIMIT 1
            """, new { day }, tx) ?? 0;

        decimal rate, earned;
        string basis, type;
        if (day >= r.MaturityDate)
        {
            // Full term at the contracted rate; days after maturity earn the savings rate on the maturity value
            type = "MATURITY";
            rate = r.Rate;
            basis = "CONTRACT";
            earned = FdMath.ContractInterest(r.Principal, r.Rate, r.InterestMode, r.OpenedOn, r.MaturityDate);
            var overdue = r.InterestMode == "CUMULATIVE" ? r.Principal + earned : r.Principal;
            earned += FdMath.SimpleInterest(overdue, sbRate, r.MaturityDate, day);
        }
        else
        {
            type = "PREMATURE";
            var scheme = (await SchemesAsync(conn, tx)).First(s => s.Code == r.SchemeCode);
            if (held < scheme.PrematureMinDays)
            {
                rate = sbRate;
                basis = "SAVINGS";
            }
            else
            {
                // The card rate for the period actually held (with the same premium), less the penalty, never above the contract rate
                var card = (await SchemesAsync(conn, tx)).Where(s => s.InterestMode == "CUMULATIVE").ToList();
                var bucket = card.Where(s => s.MinDays <= held && held <= s.MaxDays).OrderBy(s => s.Rate).FirstOrDefault()
                             ?? card.Where(s => s.MaxDays < held).OrderByDescending(s => s.MaxDays).FirstOrDefault();
                var cardRate = bucket is null ? sbRate : bucket.Rate + r.Premium;
                rate = Math.Max(0, Math.Min(cardRate, r.Rate) - scheme.PrematurePenalty);
                basis = "HELD_PERIOD";
            }
            earned = FdMath.EarnedInterest(r.Principal, rate, r.InterestMode, r.OpenedOn, day);
        }
        var now = earned - r.InterestPaid;
        var payable = r.Balance + now;
        string? blocker = null;
        if (type == "PREMATURE" && !ctx.Can("fd.close_early")) blocker = "early closure needs the manager";
        return new FdClosureQuote(r.AccountNo, type, day, held, r.Principal, rate, basis, earned, r.InterestPaid, now, payable,
            blocker is null && payable >= 0, blocker);
    }

    public static async Task<FdCloseResult> CloseAsync(NpgsqlConnection conn, RequestContext ctx, string accountNo, FdCloseInput req)
    {
        ctx.Require("txn.post");
        if (string.IsNullOrWhiteSpace(req.IdempotencyKey)) throw new DomainException("VALIDATION", "idempotencyKey is required");
        return await conn.InTransactionAsync(async tx =>
        {
            var replay = await conn.QuerySingleOrDefaultAsync<(long Id, string No)>(
                "SELECT id, voucher_no FROM voucher WHERE idempotency_key = @k", new { k = req.IdempotencyKey }, tx);
            if (replay.No is not null)
            {
                var renewed = await conn.ExecuteScalarAsync<string?>(
                    "SELECT s.account_no FROM fd_account f JOIN sub_account s ON s.id = f.sub_account_id WHERE f.open_voucher_id = @id", new { id = replay.Id }, tx);
                return new FdCloseResult(accountNo, replay.Id, replay.No, 0, renewed);
            }

            var day = await LedgerService.OpenDayAsync(conn, tx, ctx.BranchId);
            var r = await conn.QuerySingleOrDefaultAsync<FdRow>(Select + " WHERE s.account_no = @accountNo FOR UPDATE OF f", new { accountNo }, tx)
                    ?? throw DomainException.NotFound("Fixed deposit");
            if (r.BranchId != ctx.BranchId) throw new DomainException("OTHER_BRANCH_ACCOUNT", "This FD belongs to another branch");
            var q = await ComputeClosureAsync(conn, tx, ctx, r, day);
            if (q.Blocker is not null) throw DomainException.Forbidden(q.Blocker);
            if (!q.Allowed) throw DomainException.Conflict("FD_NOT_CLOSABLE", "This FD cannot be closed");

            var lines = new List<PostingLine>();
            if (q.InterestNow > 0) lines.Add(PostingLine.Dr(InterestGl, q.InterestNow));
            lines.Add(PostingLine.Dr(FdGl, r.Balance, r.AccountNo));
            if (q.InterestNow < 0) lines.Add(PostingLine.Cr(InterestGl, -q.InterestNow));

            // A loan against this FD is paid from the proceeds first; the member gets the rest
            var fdSubId = await conn.ExecuteScalarAsync<long>("SELECT id FROM sub_account WHERE account_no = @a", new { a = r.AccountNo }, tx);
            var settle = await Loans.DepositLoanService.SettleFromDepositAsync(conn, tx, fdSubId, day, q.Payable);
            if (settle is not null) lines.AddRange(settle.Lines);
            var payout = q.Payable - (settle?.Total ?? 0);

            string? newNo = null;
            long? newSub = null;
            FdQuote? renewQuote = null;
            var member = await conn.QuerySingleAsync<(long Id, string NameEn)>("SELECT id, name_en FROM member WHERE id = @id", new { id = r.MemberId }, tx);
            switch (req.To)
            {
                case "SB":
                    var sb = await MemberSavingsAsync(conn, tx, r.MemberId, null) ?? throw new DomainException("VALIDATION", "the member has no active savings account");
                    if (payout > 0) lines.Add(PostingLine.Cr(sb.Gl, payout, sb.AccountNo));
                    break;
                case "CASH":
                    if (payout > 0) lines.Add(PostingLine.Cr(CashGl, payout, await LedgerService.DrawerAsync(conn, tx, ctx.UserId, ctx.BranchId)));
                    break;
                case "RENEW":
                    if (q.Type != "MATURITY") throw new DomainException("VALIDATION", "only a matured FD can be renewed");
                    renewQuote = await BuildQuoteAsync(conn, tx, new FdQuoteInput(r.MemberId, req.RenewSchemeCode ?? r.SchemeCode, payout, req.RenewMonths, req.RenewDays), day);
                    var product = await FdProductAsync(conn, tx);
                    newSub = await conn.ExecuteScalarAsync<long>(
                        """
                        INSERT INTO sub_account (account_no, branch_id, owner_type, member_id, product_id, owner_name, control_gl_code, opened_on)
                        VALUES (next_account_no(@prefix, @b), @b, 'MEMBER', @memberId, @productId, @owner, @gl, @day) RETURNING id
                        """, new { prefix = product.Prefix, b = ctx.BranchId, memberId = member.Id, productId = product.Id, owner = member.NameEn, gl = FdGl, day }, tx);
                    newNo = await conn.ExecuteScalarAsync<string>("SELECT account_no FROM sub_account WHERE id = @newSub", new { newSub }, tx);
                    lines.Add(PostingLine.Cr(FdGl, payout, newNo));
                    break;
                default:
                    throw new DomainException("VALIDATION", "choose savings, cash or renewal");
            }

            var voucher = await LedgerService.PostAsync(conn, tx, ctx.BranchId, day, req.To == "CASH" ? VoucherTypes.Payment : VoucherTypes.Transfer,
                req.To == "RENEW" ? "FD_RENEW" : "FD_CLOSE",
                $"FD {r.AccountNo} closed ({(q.Type == "MATURITY" ? "maturity" : "early")}), interest {q.InterestNow:0.00} at {q.RateApplied:0.00}%" + (newNo is null ? "" : $", renewed as {newNo}"),
                req.IdempotencyKey, ctx.UserId, lines);

            await conn.ExecuteAsync(
                """
                UPDATE fd_account SET status = 'CLOSED', closed_on = @day, closure_type = @type, close_voucher_id = @v,
                       interest_paid = interest_paid + @interest, paid_till = @day
                 WHERE sub_account_id = (SELECT id FROM sub_account WHERE account_no = @a)
                """, new { day, type = q.Type, v = voucher.Id, interest = q.InterestNow, a = r.AccountNo }, tx);
            await conn.ExecuteAsync("UPDATE sub_account SET status = 'CLOSED', closed_on = @day WHERE account_no = @a", new { day, a = r.AccountNo }, tx);
            if (settle is not null) await Loans.DepositLoanService.SettledAsync(conn, tx, ctx, settle, day, voucher.Id, voucher.VoucherNo);
            if (renewQuote is not null)
            {
                var oldSub = await conn.ExecuteScalarAsync<long>("SELECT id FROM sub_account WHERE account_no = @a", new { a = r.AccountNo }, tx);
                var payoutSb = renewQuote.InterestMode == "CUMULATIVE" ? null : (await MemberSavingsAsync(conn, tx, r.MemberId, r.PayoutAccountNo))?.Id;
                if (renewQuote.InterestMode != "CUMULATIVE" && payoutSb is null) throw new DomainException("VALIDATION", "monthly and quarterly interest needs a savings account");
                await InsertFdAsync(conn, tx, newSub!.Value, r.MemberId, renewQuote, payoutSb, voucher.Id, oldSub);
            }
            await Audit.WriteAsync(conn, tx, ctx, req.To == "RENEW" ? "FD_RENEWED" : "FD_CLOSED", "voucher", voucher.VoucherNo,
                new { AccountNo = r.AccountNo, amount = q.Payable, type = q.Type, interest = q.InterestNow, rate = q.RateApplied, renewedAs = newNo });
            return new FdCloseResult(r.AccountNo, voucher.Id, voucher.VoucherNo, payout, newNo);
        });
    }

    // ------------------------------------------------------------------ helpers

    /// <summary>The FD product; created on first use for a sangha set up before fixed deposits existed.</summary>
    private static async Task<(short Id, string Prefix)> FdProductAsync(NpgsqlConnection conn, NpgsqlTransaction tx)
    {
        await conn.ExecuteAsync(
            """
            INSERT INTO product (code, kind, name_en, name_kn, control_gl_code, account_prefix, rules)
            SELECT 'FD', 'FIXED', 'Fixed deposit', 'ನಿರಖು ಠೇವಣಿ', '2102', 'FD', '{}'
             WHERE NOT EXISTS (SELECT 1 FROM product WHERE kind = 'FIXED')
            ON CONFLICT (code) DO NOTHING
            """, transaction: tx);
        return await conn.QuerySingleAsync<(short Id, string Prefix)>(
            "SELECT id, account_prefix FROM product WHERE kind = 'FIXED' AND is_active ORDER BY id LIMIT 1", transaction: tx);
    }

    private static async Task<DateOnly> DayAsync(NpgsqlConnection conn, NpgsqlTransaction? tx, RequestContext ctx) =>
        await conn.QuerySingleOrDefaultAsync<DateOnly?>(
            "SELECT business_date FROM business_day WHERE branch_id = @b ORDER BY (state = 'OPEN') DESC, business_date DESC LIMIT 1",
            new { b = ctx.BranchId }, tx) ?? DateOnly.FromDateTime(DateTime.Today);

    private static async Task<(long Id, string AccountNo, string Gl, decimal Balance, decimal MinBalance)?> MemberSavingsAsync(
        NpgsqlConnection conn, NpgsqlTransaction tx, long memberId, string? accountNo)
    {
        var row = await conn.QuerySingleOrDefaultAsync<(long Id, string AccountNo, string Gl, decimal Balance, string Rules)>(
            """
            SELECT s.id, s.account_no, s.control_gl_code, coalesce(ab.balance, 0), p.rules::text
              FROM sub_account s JOIN product p ON p.id = s.product_id LEFT JOIN account_balance ab ON ab.sub_account_id = s.id
             WHERE s.member_id = @memberId AND p.kind = 'SAVINGS' AND s.status = 'ACTIVE' AND (@accountNo::text IS NULL OR s.account_no = @accountNo::text)
             ORDER BY s.id LIMIT 1
            """, new { memberId, accountNo }, tx);
        if (row.AccountNo is null) return null;
        return (row.Id, row.AccountNo, row.Gl, row.Balance, Accounts.SavingsRules.Parse(row.Rules).MinBalance);
    }

    private const string Select =
        """
        SELECT s.account_no AS "AccountNo", f.member_id AS "MemberId", m.member_no AS "MemberNo", m.name_en AS "MemberName",
               m.name_kn AS "MemberNameKn", m.father_or_spouse AS "FatherOrSpouse", f.scheme_code AS "SchemeCode",
               sc.name_en AS "SchemeNameEn", sc.name_kn AS "SchemeNameKn", f.principal AS "Principal", f.rate AS "Rate",
               f.premium AS "Premium", f.premium_kind AS "PremiumKind", f.interest_mode AS "InterestMode", f.opened_on AS "OpenedOn",
               f.tenure_days AS "TenureDays", f.maturity_date AS "MaturityDate", f.maturity_amount AS "MaturityAmount",
               ps.account_no AS "PayoutAccountNo", f.paid_till AS "PaidTill", f.interest_paid AS "InterestPaid", f.status AS "Status",
               f.closed_on AS "ClosedOn", f.closure_type AS "ClosureType", rf.account_no AS "RenewedFrom",
               (SELECT rs.account_no FROM fd_account rt JOIN sub_account rs ON rs.id = rt.sub_account_id WHERE rt.renewed_from_id = f.sub_account_id) AS "RenewedTo",
               f.open_voucher_id AS "OpenVoucherId", ov.voucher_no AS "OpenVoucherNo", f.close_voucher_id AS "CloseVoucherId",
               cv.voucher_no AS "CloseVoucherNo", b.code AS "BranchCode", coalesce(ab.balance, 0) AS "Balance", s.branch_id AS "BranchId"
          FROM fd_account f
          JOIN sub_account s ON s.id = f.sub_account_id
          JOIN branch b ON b.id = s.branch_id
          JOIN member m ON m.id = f.member_id
          JOIN fd_scheme sc ON sc.code = f.scheme_code
          LEFT JOIN account_balance ab ON ab.sub_account_id = s.id
          LEFT JOIN sub_account ps ON ps.id = f.payout_account_id
          LEFT JOIN sub_account rf ON rf.id = f.renewed_from_id
          LEFT JOIN voucher ov ON ov.id = f.open_voucher_id
          LEFT JOIN voucher cv ON cv.id = f.close_voucher_id
        """;

    private sealed record FdRow(string AccountNo, long MemberId, string MemberNo, string MemberName, string? MemberNameKn, string? FatherOrSpouse,
        string SchemeCode, string SchemeNameEn, string SchemeNameKn, decimal Principal, decimal Rate, decimal Premium, string? PremiumKind,
        string InterestMode, DateOnly OpenedOn, int TenureDays, DateOnly MaturityDate, decimal MaturityAmount, string? PayoutAccountNo,
        DateOnly PaidTill, decimal InterestPaid, string Status, DateOnly? ClosedOn, string? ClosureType, string? RenewedFrom, string? RenewedTo,
        long? OpenVoucherId, string? OpenVoucherNo, long? CloseVoucherId, string? CloseVoucherNo, string BranchCode, decimal Balance, short BranchId);
}

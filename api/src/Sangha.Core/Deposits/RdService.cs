using Dapper;
using Npgsql;
using Sangha.Core.Common;
using Sangha.Core.Data;
using Sangha.Core.Ledger;

namespace Sangha.Core.Deposits;

public sealed record RdScheme(string Code, string NameEn, string NameKn, int Months, decimal Rate, decimal SeniorExtra, decimal WomenExtra,
    decimal MinInstalment, decimal? MaxInstalment, decimal LateFeePer100, int MaxMissed, decimal PrematurePenalty, int PrematureMinMonths,
    bool IsActive, int Sort);

public sealed record RdQuoteInput(long MemberId, string SchemeCode, decimal Instalment);
public sealed record RdQuote(string SchemeCode, decimal Instalment, int Months, decimal BaseRate, decimal Premium, string? PremiumKind, decimal Rate,
    DateOnly OpenedOn, DateOnly MaturityDate, decimal TotalDeposit, decimal MaturityAmount, decimal Interest, string? Problem);
public sealed record RdOpenInput(long MemberId, string SchemeCode, decimal Instalment, string Source, string IdempotencyKey);

public sealed record RdScheduleRow(int Seq, DateOnly DueOn, DateOnly? PaidOn, decimal? Fine, decimal? FineWaived, string Status, long? VoucherId, string? VoucherNo);
public sealed record RdDues(int DueCount, int Paid, int Missed, int Remaining, DateOnly? NextDueOn, decimal FineNow, decimal AmountToClearDues,
    bool Blocked, bool Matured);
public sealed record RdClosureQuote(string Type, DateOnly ClosingOn, int MonthsHeld, decimal Deposited, decimal RateApplied, string Basis,
    decimal Interest, decimal Payable, string? Blocker);
public sealed record RdView(string AccountNo, string Status, long MemberId, string MemberNo, string MemberName, string? MemberNameKn,
    string SchemeCode, string SchemeNameEn, string SchemeNameKn, decimal Instalment, int Months, decimal Rate, decimal Premium, string? PremiumKind,
    decimal LateFeePer100, int MaxMissed, DateOnly OpenedOn, DateOnly MaturityDate, decimal MaturityAmount, decimal Balance, int InstalmentsPaid,
    decimal FinesPaid, decimal FinesWaived, DateOnly? ClosedOn, string? ClosureType, decimal InterestPaid, string? AllowedBy, DateTime? AllowedAt,
    long? OpenVoucherId, string? OpenVoucherNo, long? CloseVoucherId, string? CloseVoucherNo, string OpenedBy, DateOnly BusinessDate,
    RdDues Dues, RdClosureQuote? Closure, IReadOnlyList<RdScheduleRow> Schedule);

public sealed record RdPayInput(int Count, string Via, bool WaiveFine, string IdempotencyKey);
public sealed record RdPayResult(long VoucherId, string VoucherNo, int Instalments, decimal Amount, decimal Fine, decimal Waived, decimal Total);
public sealed record RdCloseInput(string To, string IdempotencyKey);
public sealed record RdCloseResult(long VoucherId, string VoucherNo, decimal Payable);

public sealed record RdListQuery(string? View = null, string? Q = null, string? Scheme = null);
public sealed record RdListItem(string AccountNo, long MemberId, string MemberNo, string MemberName, string? MemberNameKn, string SchemeCode,
    decimal Instalment, int Months, decimal Rate, DateOnly OpenedOn, DateOnly MaturityDate, decimal MaturityAmount, int InstalmentsPaid,
    int DueCount, int Missed, bool Blocked, decimal Balance, string Status, DateOnly? ClosedOn, string? ClosureType);
public sealed record RdListResult(IReadOnlyList<RdListItem> Items, int Count, decimal TotalBalance, decimal MonthlyCollection, DateOnly BusinessDate,
    int Active, int Due, int Defaulted, int Matured, int Closed);

/// <summary>
/// Recurring deposits: opening with the first instalment, monthly instalments (with fines when late), a stop after
/// too many missed months until the manager allows more, and closing at maturity or early.
/// </summary>
public static class RdService
{
    private const string RdGl = "2103";
    private const string InterestGl = "5103";
    private const string FineGl = "4407";
    private const string CashGl = "3102";

    // ---------------- Schemes ----------------

    private const string SchemeSql =
        """
        SELECT code AS "Code", name_en AS "NameEn", name_kn AS "NameKn", months AS "Months", rate AS "Rate", senior_extra AS "SeniorExtra",
               women_extra AS "WomenExtra", min_instalment AS "MinInstalment", max_instalment AS "MaxInstalment", late_fee_per_100 AS "LateFeePer100",
               max_missed AS "MaxMissed", premature_penalty AS "PrematurePenalty", premature_min_months AS "PrematureMinMonths",
               is_active AS "IsActive", sort::int AS "Sort"
          FROM rd_scheme
        """;

    public static async Task<IReadOnlyList<RdScheme>> SchemesAsync(NpgsqlConnection conn, NpgsqlTransaction? tx = null) =>
        (await conn.QueryAsync<RdScheme>(SchemeSql + " ORDER BY sort, months", transaction: tx)).ToList();

    public static async Task<RdScheme> SaveSchemeAsync(NpgsqlConnection conn, RequestContext ctx, string? code, RdScheme s)
    {
        ctx.Require("settings.edit");
        var key = (code ?? s.Code ?? "").Trim().ToUpperInvariant();
        if (!System.Text.RegularExpressions.Regex.IsMatch(key, "^[A-Z0-9]{2,10}$")) throw new DomainException("VALIDATION", "code must be 2-10 letters or digits");
        if (string.IsNullOrWhiteSpace(s.NameEn) || string.IsNullOrWhiteSpace(s.NameKn)) throw new DomainException("VALIDATION", "names in English and Kannada are required");
        if (s.Months is < 6 or > 120) throw new DomainException("VALIDATION", "tenure must be 6 to 120 months");
        if (s.Rate is <= 0 or >= 30) throw new DomainException("VALIDATION", "rate must be between 0 and 30");
        await conn.InTransactionAsync(async tx =>
        {
            var exists = await conn.ExecuteScalarAsync<bool>("SELECT EXISTS (SELECT 1 FROM rd_scheme WHERE code = @key)", new { key }, tx);
            if (code is null && exists) throw DomainException.Conflict("SCHEME_EXISTS", "A scheme with this code already exists");
            if (code is not null && !exists) throw DomainException.NotFound("RD scheme");
            await conn.ExecuteAsync(
                """
                INSERT INTO rd_scheme (code, name_en, name_kn, months, rate, senior_extra, women_extra, min_instalment, max_instalment,
                                       late_fee_per_100, max_missed, premature_penalty, premature_min_months, is_active, sort)
                VALUES (@key, @NameEn, @NameKn, @Months, @Rate, @SeniorExtra, @WomenExtra, @MinInstalment, @MaxInstalment,
                        @LateFeePer100, @MaxMissed, @PrematurePenalty, @PrematureMinMonths, @IsActive, @Sort)
                ON CONFLICT (code) DO UPDATE SET name_en = excluded.name_en, name_kn = excluded.name_kn, months = excluded.months, rate = excluded.rate,
                    senior_extra = excluded.senior_extra, women_extra = excluded.women_extra, min_instalment = excluded.min_instalment,
                    max_instalment = excluded.max_instalment, late_fee_per_100 = excluded.late_fee_per_100, max_missed = excluded.max_missed,
                    premature_penalty = excluded.premature_penalty, premature_min_months = excluded.premature_min_months,
                    is_active = excluded.is_active, sort = excluded.sort
                """, new
                {
                    key, NameEn = s.NameEn.Trim(), NameKn = s.NameKn.Trim(), s.Months, s.Rate, s.SeniorExtra, s.WomenExtra, s.MinInstalment, s.MaxInstalment,
                    s.LateFeePer100, s.MaxMissed, s.PrematurePenalty, s.PrematureMinMonths, s.IsActive, Sort = (short)s.Sort,
                }, tx);
            await Audit.WriteAsync(conn, tx, ctx, "SETTING_CHANGED", "rd_scheme", key, new { section = "RD_SCHEME", s.Months, s.Rate, s.IsActive });
            return 0;
        });
        return (await SchemesAsync(conn)).First(x => x.Code == key);
    }

    // ---------------- Opening ----------------

    private static async Task<DateOnly> DayAsync(NpgsqlConnection conn, NpgsqlTransaction? tx, short branchId) =>
        await conn.QuerySingleOrDefaultAsync<DateOnly?>(
            "SELECT business_date FROM business_day WHERE branch_id = @b ORDER BY (state = 'OPEN') DESC, business_date DESC LIMIT 1",
            new { b = branchId }, tx) ?? DateOnly.FromDateTime(DateTime.Today);

    private static async Task<RdQuote> BuildQuoteAsync(NpgsqlConnection conn, NpgsqlTransaction? tx, RdQuoteInput req, DateOnly day)
    {
        var scheme = (await SchemesAsync(conn, tx)).FirstOrDefault(s => s.Code == req.SchemeCode && s.IsActive)
                     ?? throw new DomainException("VALIDATION", "choose an RD scheme");
        var member = await conn.QuerySingleOrDefaultAsync<(DateOnly? Dob, string? Gender)>(
            "SELECT date_of_birth, gender FROM member WHERE id = @id", new { id = req.MemberId }, tx);
        var senior = member.Dob is { } dob && dob.AddYears(60) <= day;
        var (premium, kind) = senior && scheme.SeniorExtra > 0 ? (scheme.SeniorExtra, "SENIOR")
            : member.Gender == "F" && scheme.WomenExtra > 0 ? (scheme.WomenExtra, "WOMEN") : (0m, (string?)null);
        var rate = scheme.Rate + premium;
        string? problem = null;
        if (req.Instalment < scheme.MinInstalment) problem = $"The instalment must be at least ₹{scheme.MinInstalment:0}";
        else if (scheme.MaxInstalment is { } max && req.Instalment > max) problem = $"The instalment can be at most ₹{max:0}";
        else if (req.Instalment != Math.Round(req.Instalment, 0)) problem = "The instalment must be in whole rupees";
        var maturity = RdMath.ExpectedMaturity(req.Instalment, scheme.Months, rate, day);
        var deposit = req.Instalment * scheme.Months;
        return new RdQuote(scheme.Code, req.Instalment, scheme.Months, scheme.Rate, premium, kind, rate, day, RdMath.Maturity(day, scheme.Months),
            deposit, maturity, maturity - deposit, problem);
    }

    public static async Task<RdQuote> QuoteAsync(NpgsqlConnection conn, RequestContext ctx, RdQuoteInput req)
    {
        ctx.Require("member.view");
        return await BuildQuoteAsync(conn, null, req, await DayAsync(conn, null, ctx.BranchId));
    }

    private static async Task<(long Id, string AccountNo, string Gl, decimal Balance, decimal MinBalance)?> SavingsAsync(
        NpgsqlConnection conn, NpgsqlTransaction tx, long memberId)
    {
        var row = await conn.QuerySingleOrDefaultAsync<(long Id, string AccountNo, string Gl, decimal Balance, string Rules)>(
            """
            SELECT s.id, s.account_no, s.control_gl_code, coalesce(ab.balance, 0), p.rules::text
              FROM sub_account s JOIN product p ON p.id = s.product_id LEFT JOIN account_balance ab ON ab.sub_account_id = s.id
             WHERE s.member_id = @memberId AND p.kind = 'SAVINGS' AND s.status = 'ACTIVE' ORDER BY s.id LIMIT 1
            """, new { memberId }, tx);
        if (row.AccountNo is null) return null;
        return (row.Id, row.AccountNo, row.Gl, row.Balance, Accounts.SavingsRules.Parse(row.Rules).MinBalance);
    }

    /// <summary>Money in from the counter or the member's savings: the debit side of an instalment or an opening.</summary>
    private static async Task<PostingLine> SourceAsync(NpgsqlConnection conn, NpgsqlTransaction tx, RequestContext ctx, long memberId, string via, decimal amount)
    {
        switch (via)
        {
            case "CASH":
                return PostingLine.Dr(CashGl, amount, await LedgerService.DrawerAsync(conn, tx, ctx.UserId, ctx.BranchId));
            case "SB":
                var sb = await SavingsAsync(conn, tx, memberId) ?? throw new DomainException("VALIDATION", "the member has no active savings account");
                if (sb.Balance - amount < sb.MinBalance)
                    throw new DomainException("MIN_BALANCE", $"Savings would fall to {sb.Balance - amount:0.00}; the minimum balance is {sb.MinBalance:0.00}");
                return PostingLine.Dr(sb.Gl, amount, sb.AccountNo);
            default:
                throw new DomainException("VALIDATION", "choose cash or the member's savings account");
        }
    }

    public static async Task<RdView> OpenAsync(NpgsqlConnection conn, RequestContext ctx, RdOpenInput req)
    {
        ctx.Require("txn.post");
        if (string.IsNullOrWhiteSpace(req.IdempotencyKey)) throw new DomainException("VALIDATION", "idempotencyKey is required");
        var accountNo = await conn.InTransactionAsync(async tx =>
        {
            var existing = await conn.QuerySingleOrDefaultAsync<string>(
                "SELECT s.account_no FROM rd_account r JOIN sub_account s ON s.id = r.sub_account_id JOIN voucher v ON v.id = r.open_voucher_id WHERE v.idempotency_key = @k",
                new { k = req.IdempotencyKey }, tx);
            if (existing is not null) return existing;

            var day = await LedgerService.OpenDayAsync(conn, tx, ctx.BranchId);
            var member = await conn.QuerySingleOrDefaultAsync<(long Id, string NameEn, string Status, short Branch)>(
                "SELECT id, name_en, status, home_branch_id FROM member WHERE id = @id FOR UPDATE", new { id = req.MemberId }, tx);
            if (member.NameEn is null) throw DomainException.NotFound("Member");
            if (member.Status != "ACTIVE") throw DomainException.Conflict("MEMBER_NOT_ACTIVE", "This member is not active");
            if (member.Branch != ctx.BranchId) throw new DomainException("OTHER_BRANCH_MEMBER", "Open the RD at the member's home branch");
            var q = await BuildQuoteAsync(conn, tx, new RdQuoteInput(member.Id, req.SchemeCode, req.Instalment), day);
            if (q.Problem is not null) throw new DomainException("VALIDATION", q.Problem);
            var scheme = (await SchemesAsync(conn, tx)).First(s => s.Code == q.SchemeCode);
            var source = await SourceAsync(conn, tx, ctx, member.Id, req.Source, req.Instalment);

            var product = await conn.QuerySingleOrDefaultAsync<(short Id, string Prefix)>(
                "SELECT id, account_prefix FROM product WHERE kind = 'RECURRING' AND is_active ORDER BY id LIMIT 1", transaction: tx);
            if (product.Prefix is null) throw DomainException.NotFound("Recurring deposit product");
            var subId = await conn.ExecuteScalarAsync<long>(
                """
                INSERT INTO sub_account (account_no, branch_id, owner_type, member_id, product_id, owner_name, control_gl_code, opened_on)
                VALUES (next_account_no(@prefix, @b), @b, 'MEMBER', @memberId, @productId, @owner, @gl, @day) RETURNING id
                """, new { prefix = product.Prefix, b = ctx.BranchId, memberId = member.Id, productId = product.Id, owner = member.NameEn, gl = RdGl, day }, tx);
            var no = await conn.ExecuteScalarAsync<string>("SELECT account_no FROM sub_account WHERE id = @subId", new { subId }, tx);
            var voucher = await LedgerService.PostAsync(conn, tx, ctx.BranchId, day, req.Source == "CASH" ? VoucherTypes.Receipt : VoucherTypes.Transfer,
                "RD_OPEN", $"RD {no} opened: {q.SchemeCode}, ₹{q.Instalment:0} a month for {q.Months} months at {q.Rate:0.00}%; instalment 1",
                req.IdempotencyKey, ctx.UserId, [source, PostingLine.Cr(RdGl, req.Instalment, no)]);
            await conn.ExecuteAsync(
                """
                INSERT INTO rd_account (sub_account_id, scheme_code, member_id, instalment, months, rate, premium, premium_kind, late_fee_per_100, max_missed,
                                        opened_on, maturity_date, maturity_amount, instalments_paid, open_voucher_id)
                VALUES (@subId, @scheme, @member, @instalment, @months, @rate, @premium, @kind, @fee, @maxMissed, @day, @maturity, @maturityAmount, 1, @v)
                """, new
                {
                    subId, scheme = q.SchemeCode, member = member.Id, instalment = q.Instalment, months = q.Months, rate = q.Rate, premium = q.Premium,
                    kind = q.PremiumKind, fee = scheme.LateFeePer100, maxMissed = scheme.MaxMissed, day, maturity = q.MaturityDate,
                    maturityAmount = q.MaturityAmount, v = voucher.Id,
                }, tx);
            await conn.ExecuteAsync(
                "INSERT INTO rd_instalment (sub_account_id, seq, due_on, paid_on, amount, voucher_id) VALUES (@subId, 1, @day, @day, @amount, @v)",
                new { subId, day, amount = q.Instalment, v = voucher.Id }, tx);
            await Audit.WriteAsync(conn, tx, ctx, "RD_OPENED", "voucher", voucher.VoucherNo,
                new { AccountNo = no, instalment = q.Instalment, months = q.Months, rate = q.Rate, maturity = q.MaturityDate.ToString("dd-MM-yyyy") });
            return no!;
        });
        return await GetAsync(conn, ctx, accountNo);
    }

    // ---------------- Reading ----------------

    private sealed record Row(long SubAccountId, string AccountNo, short BranchId, string Status, long MemberId, string MemberNo, string MemberName,
        string? MemberNameKn, string SchemeCode, string SchemeNameEn, string SchemeNameKn, decimal Instalment, int Months, decimal Rate, decimal Premium,
        string? PremiumKind, decimal LateFeePer100, int MaxMissed, DateOnly OpenedOn, DateOnly MaturityDate, decimal MaturityAmount, decimal Balance,
        int InstalmentsPaid, decimal FinesPaid, decimal FinesWaived, DateOnly? ClosedOn, string? ClosureType, decimal InterestPaid, string? AllowedBy,
        DateTime? AllowedAt, long? OpenVoucherId, string? OpenVoucherNo, long? CloseVoucherId, string? CloseVoucherNo, string OpenedBy,
        decimal PrematurePenalty, int PrematureMinMonths);

    private const string Select =
        """
        SELECT r.sub_account_id AS "SubAccountId", s.account_no AS "AccountNo", s.branch_id AS "BranchId", r.status AS "Status", r.member_id AS "MemberId",
               m.member_no AS "MemberNo", m.name_en AS "MemberName", m.name_kn AS "MemberNameKn", r.scheme_code AS "SchemeCode",
               sc.name_en AS "SchemeNameEn", sc.name_kn AS "SchemeNameKn", r.instalment AS "Instalment", r.months AS "Months", r.rate AS "Rate",
               r.premium AS "Premium", r.premium_kind AS "PremiumKind", r.late_fee_per_100 AS "LateFeePer100", r.max_missed AS "MaxMissed",
               r.opened_on AS "OpenedOn", r.maturity_date AS "MaturityDate", r.maturity_amount AS "MaturityAmount", coalesce(ab.balance, 0) AS "Balance",
               r.instalments_paid AS "InstalmentsPaid", r.fines_paid AS "FinesPaid", r.fines_waived AS "FinesWaived", r.closed_on AS "ClosedOn",
               r.closure_type AS "ClosureType", r.interest_paid AS "InterestPaid", coalesce(au.full_name, au.username) AS "AllowedBy", r.allowed_at AS "AllowedAt",
               r.open_voucher_id AS "OpenVoucherId", ov.voucher_no AS "OpenVoucherNo", r.close_voucher_id AS "CloseVoucherId", cv.voucher_no AS "CloseVoucherNo",
               coalesce(ou.full_name, ou.username) AS "OpenedBy", sc.premature_penalty AS "PrematurePenalty", sc.premature_min_months AS "PrematureMinMonths"
          FROM rd_account r
          JOIN sub_account s ON s.id = r.sub_account_id
          JOIN member m ON m.id = r.member_id
          JOIN rd_scheme sc ON sc.code = r.scheme_code
          LEFT JOIN account_balance ab ON ab.sub_account_id = s.id
          LEFT JOIN voucher ov ON ov.id = r.open_voucher_id
          LEFT JOIN app_user ou ON ou.id = ov.maker_id
          LEFT JOIN voucher cv ON cv.id = r.close_voucher_id
          LEFT JOIN app_user au ON au.id = r.allowed_by
        """;

    private sealed record PaidRow(int Seq, DateOnly DueOn, DateOnly PaidOn, decimal Amount, decimal Fine, decimal FineWaived, long VoucherId, string VoucherNo);

    private static async Task<List<PaidRow>> PaidAsync(NpgsqlConnection conn, NpgsqlTransaction? tx, long subId) =>
        (await conn.QueryAsync<PaidRow>(
            """
            SELECT i.seq AS "Seq", i.due_on AS "DueOn", i.paid_on AS "PaidOn", i.amount AS "Amount", i.fine AS "Fine", i.fine_waived AS "FineWaived",
                   i.voucher_id AS "VoucherId", v.voucher_no AS "VoucherNo"
              FROM rd_instalment i JOIN voucher v ON v.id = i.voucher_id WHERE i.sub_account_id = @subId ORDER BY i.seq
            """, new { subId }, tx)).ToList();

    private static RdDues DuesOf(Row r, DateOnly day)
    {
        var dueCount = RdMath.DueCount(r.OpenedOn, r.Months, day);
        var missed = Math.Max(0, dueCount - r.InstalmentsPaid);
        decimal fine = 0;
        for (var k = r.InstalmentsPaid + 1; k <= dueCount; k++)
            fine += RdMath.Fine(r.Instalment, r.LateFeePer100, RdMath.MonthsLate(RdMath.DueOn(r.OpenedOn, k), day));
        var matured = day >= r.MaturityDate;
        DateOnly? next = r.InstalmentsPaid < r.Months ? RdMath.DueOn(r.OpenedOn, r.InstalmentsPaid + 1) : null;
        return new RdDues(dueCount, r.InstalmentsPaid, missed, r.Months - r.InstalmentsPaid, next, fine, missed * r.Instalment + fine,
            r.Status == "ACTIVE" && missed >= r.MaxMissed && r.AllowedAt is null, matured);
    }

    private static async Task<decimal> SavingsRateAsync(NpgsqlConnection conn, NpgsqlTransaction? tx, DateOnly day) =>
        await conn.ExecuteScalarAsync<decimal?>(
            """
            SELECT r.rate FROM product_rate r JOIN product p ON p.id = r.product_id
             WHERE p.kind = 'SAVINGS' AND r.effective_from <= @day ORDER BY r.effective_from DESC LIMIT 1
            """, new { day }, tx) ?? 0;

    private static async Task<RdClosureQuote> ClosureAsync(NpgsqlConnection conn, NpgsqlTransaction? tx, RequestContext ctx, Row r, List<PaidRow> paid, DateOnly day)
    {
        var deposited = paid.Sum(p => p.Amount);
        var held = RdMath.WholeMonths(r.OpenedOn, day);
        var items = paid.Select(p => (p.Seq, p.Amount, p.PaidOn)).ToList();
        if (day >= r.MaturityDate)
        {
            // The contracted rate up to maturity; days after maturity earn the savings rate on the maturity value
            var value = RdMath.Value(items, r.OpenedOn, r.Rate, r.MaturityDate);
            var after = FdMath.SimpleInterest(value, await SavingsRateAsync(conn, tx, day), r.MaturityDate, day);
            var interest = value - deposited + after;
            return new RdClosureQuote("MATURITY", day, held, deposited, r.Rate, "CONTRACT", interest, deposited + interest, null);
        }
        string? blocker = ctx.Can("rd.close_early") ? null : "early closure needs the manager";
        if (held < r.PrematureMinMonths)
            return new RdClosureQuote("PREMATURE", day, held, deposited, 0, "TOO_EARLY", 0, deposited, blocker);
        var rate = Math.Max(0, await SavingsRateAsync(conn, tx, day) - r.PrematurePenalty);
        var early = RdMath.Value(items, r.OpenedOn, rate, day) - deposited;
        return new RdClosureQuote("PREMATURE", day, held, deposited, rate, "SAVINGS_LESS_PENALTY", early, deposited + early, blocker);
    }

    private static List<RdScheduleRow> Schedule(Row r, List<PaidRow> paid, DateOnly day)
    {
        var rows = new List<RdScheduleRow>();
        for (var k = 1; k <= r.Months; k++)
        {
            var due = RdMath.DueOn(r.OpenedOn, k);
            var p = paid.FirstOrDefault(x => x.Seq == k);
            string status = p is not null ? (p.PaidOn > p.DueOn ? "PAID_LATE" : "PAID")
                : r.Status != "ACTIVE" || day >= r.MaturityDate ? "NOT_PAID"
                : due < day ? "OVERDUE" : due == day ? "DUE" : "UPCOMING";
            rows.Add(new RdScheduleRow(k, due, p?.PaidOn, p?.Fine, p?.FineWaived, status, p?.VoucherId, p?.VoucherNo));
        }
        return rows;
    }

    public static async Task<RdView> GetAsync(NpgsqlConnection conn, RequestContext ctx, string accountNo)
    {
        ctx.Require("member.view");
        var day = await DayAsync(conn, null, ctx.BranchId);
        var r = await conn.QuerySingleOrDefaultAsync<Row>(Select + " WHERE s.account_no = @accountNo", new { accountNo })
                ?? throw DomainException.NotFound("Recurring deposit");
        var paid = await PaidAsync(conn, null, r.SubAccountId);
        var closure = r.Status == "ACTIVE" ? await ClosureAsync(conn, null, ctx, r, paid, day) : null;
        return new RdView(r.AccountNo, r.Status, r.MemberId, r.MemberNo, r.MemberName, r.MemberNameKn, r.SchemeCode, r.SchemeNameEn, r.SchemeNameKn,
            r.Instalment, r.Months, r.Rate, r.Premium, r.PremiumKind, r.LateFeePer100, r.MaxMissed, r.OpenedOn, r.MaturityDate, r.MaturityAmount, r.Balance,
            r.InstalmentsPaid, r.FinesPaid, r.FinesWaived, r.ClosedOn, r.ClosureType, r.InterestPaid, r.AllowedBy, r.AllowedAt, r.OpenVoucherId,
            r.OpenVoucherNo, r.CloseVoucherId, r.CloseVoucherNo, r.OpenedBy, day, DuesOf(r, day), closure, Schedule(r, paid, day));
    }

    // ---------------- Instalments ----------------

    /// <summary>Pays the next <c>Count</c> instalments, oldest first, with the fine on any that are late. Paying ahead is allowed.</summary>
    public static async Task<RdPayResult> PayAsync(NpgsqlConnection conn, RequestContext ctx, string accountNo, RdPayInput req)
    {
        ctx.Require("txn.post");
        if (string.IsNullOrWhiteSpace(req.IdempotencyKey)) throw new DomainException("VALIDATION", "idempotencyKey is required");
        if (req.Count < 1) throw new DomainException("VALIDATION", "pay at least one instalment");
        if (req.WaiveFine) ctx.Require("txn.approve");
        return await conn.InTransactionAsync(async tx =>
        {
            var replay = await conn.QuerySingleOrDefaultAsync<(long Id, string No)>("SELECT id, voucher_no FROM voucher WHERE idempotency_key = @k", new { k = req.IdempotencyKey }, tx);
            if (replay.No is not null) return new RdPayResult(replay.Id, replay.No, 0, 0, 0, 0, 0);
            var day = await LedgerService.OpenDayAsync(conn, tx, ctx.BranchId);
            var r = await conn.QuerySingleOrDefaultAsync<Row>(Select + " WHERE s.account_no = @accountNo FOR UPDATE OF r", new { accountNo }, tx)
                    ?? throw DomainException.NotFound("Recurring deposit");
            if (r.BranchId != ctx.BranchId) throw new DomainException("OTHER_BRANCH_ACCOUNT", "This RD belongs to another branch");
            if (r.Status != "ACTIVE") throw DomainException.Conflict("RD_CLOSED", "This RD is closed");
            if (day >= r.MaturityDate) throw DomainException.Conflict("RD_MATURED", "This RD has matured; close it to pay the member");
            var dues = DuesOf(r, day);
            if (dues.Blocked) throw DomainException.Conflict("RD_BLOCKED", $"{dues.Missed} instalments are missed; the manager must allow further payments");
            if (req.Count > dues.Remaining) throw new DomainException("VALIDATION", $"only {dues.Remaining} instalments are left");

            var rows = new List<(int Seq, DateOnly Due, decimal Fine)>();
            for (var k = r.InstalmentsPaid + 1; k <= r.InstalmentsPaid + req.Count; k++)
            {
                var due = RdMath.DueOn(r.OpenedOn, k);
                rows.Add((k, due, RdMath.Fine(r.Instalment, r.LateFeePer100, RdMath.MonthsLate(due, day))));
            }
            var amount = r.Instalment * req.Count;
            var fine = rows.Sum(x => x.Fine);
            var charged = req.WaiveFine ? 0 : fine;
            var total = amount + charged;
            var source = await SourceAsync(conn, tx, ctx, r.MemberId, req.Via, total);
            var lines = new List<PostingLine> { source, PostingLine.Cr(RdGl, amount, r.AccountNo) };
            if (charged > 0) lines.Add(PostingLine.Cr(FineGl, charged));
            var label = req.Count == 1 ? $"instalment {rows[0].Seq}" : $"instalments {rows[0].Seq}-{rows[^1].Seq}";
            var voucher = await LedgerService.PostAsync(conn, tx, ctx.BranchId, day, req.Via == "CASH" ? VoucherTypes.Receipt : VoucherTypes.Transfer,
                "RD_INSTALMENT", $"RD {r.AccountNo} {label}" + (charged > 0 ? $", fine {charged:0.00}" : fine > 0 ? ", fine waived" : ""),
                req.IdempotencyKey, ctx.UserId, lines);
            foreach (var x in rows)
                await conn.ExecuteAsync(
                    """
                    INSERT INTO rd_instalment (sub_account_id, seq, due_on, paid_on, amount, fine, fine_waived, voucher_id)
                    VALUES (@id, @seq, @due, @day, @amount, @fine, @waived, @v)
                    """, new { id = r.SubAccountId, seq = x.Seq, due = x.Due, day, amount = r.Instalment, fine = req.WaiveFine ? 0 : x.Fine,
                               waived = req.WaiveFine ? x.Fine : 0, v = voucher.Id }, tx);
            var paidNow = r.InstalmentsPaid + req.Count;
            // Once the member has caught up, the manager's permission is no longer needed (or kept)
            var caughtUp = RdMath.DueCount(r.OpenedOn, r.Months, day) - paidNow <= 0;
            await conn.ExecuteAsync(
                """
                UPDATE rd_account SET instalments_paid = @paidNow, fines_paid = fines_paid + @charged, fines_waived = fines_waived + @waived,
                       allowed_by = CASE WHEN @caughtUp THEN NULL ELSE allowed_by END, allowed_at = CASE WHEN @caughtUp THEN NULL ELSE allowed_at END
                 WHERE sub_account_id = @id
                """, new { paidNow, charged, waived = req.WaiveFine ? fine : 0, caughtUp, id = r.SubAccountId }, tx);
            await Audit.WriteAsync(conn, tx, ctx, "RD_INSTALMENT", "voucher", voucher.VoucherNo,
                new { AccountNo = r.AccountNo, instalments = req.Count, amount, fine = charged, waived = req.WaiveFine ? fine : 0 });
            return new RdPayResult(voucher.Id, voucher.VoucherNo, req.Count, amount, charged, req.WaiveFine ? fine : 0, total);
        });
    }

    /// <summary>The manager lets a stopped RD take payments again (the member has come to catch up).</summary>
    public static async Task<RdView> AllowAsync(NpgsqlConnection conn, RequestContext ctx, string accountNo)
    {
        ctx.Require("txn.approve");
        await conn.InTransactionAsync(async tx =>
        {
            var n = await conn.ExecuteAsync(
                """
                UPDATE rd_account r SET allowed_by = @u, allowed_at = now()
                  FROM sub_account s WHERE s.id = r.sub_account_id AND s.account_no = @accountNo AND s.branch_id = @b AND r.status = 'ACTIVE'
                """, new { u = ctx.UserId, accountNo, b = ctx.BranchId }, tx);
            if (n == 0) throw DomainException.NotFound("Recurring deposit");
            await Audit.WriteAsync(conn, tx, ctx, "RD_ALLOWED", "sub_account", accountNo);
            return 0;
        });
        return await GetAsync(conn, ctx, accountNo);
    }

    // ---------------- Closing ----------------

    public static async Task<RdCloseResult> CloseAsync(NpgsqlConnection conn, RequestContext ctx, string accountNo, RdCloseInput req)
    {
        ctx.Require("txn.post");
        if (string.IsNullOrWhiteSpace(req.IdempotencyKey)) throw new DomainException("VALIDATION", "idempotencyKey is required");
        return await conn.InTransactionAsync(async tx =>
        {
            var replay = await conn.QuerySingleOrDefaultAsync<(long Id, string No)>("SELECT id, voucher_no FROM voucher WHERE idempotency_key = @k", new { k = req.IdempotencyKey }, tx);
            if (replay.No is not null) return new RdCloseResult(replay.Id, replay.No, 0);
            var day = await LedgerService.OpenDayAsync(conn, tx, ctx.BranchId);
            var r = await conn.QuerySingleOrDefaultAsync<Row>(Select + " WHERE s.account_no = @accountNo FOR UPDATE OF r", new { accountNo }, tx)
                    ?? throw DomainException.NotFound("Recurring deposit");
            if (r.BranchId != ctx.BranchId) throw new DomainException("OTHER_BRANCH_ACCOUNT", "This RD belongs to another branch");
            if (r.Status != "ACTIVE") throw DomainException.Conflict("RD_CLOSED", "This RD is already closed");
            var paid = await PaidAsync(conn, tx, r.SubAccountId);
            var q = await ClosureAsync(conn, tx, ctx, r, paid, day);
            if (q.Blocker is not null) throw DomainException.Forbidden(q.Blocker);
            var interest = RdMath.Round(q.Interest);
            var payable = r.Balance + interest;

            var lines = new List<PostingLine> { PostingLine.Dr(RdGl, r.Balance, r.AccountNo) };
            if (interest > 0) lines.Add(PostingLine.Dr(InterestGl, interest));
            // A loan against this RD is paid from the proceeds first; the member gets the rest
            var settle = await Loans.DepositLoanService.SettleFromDepositAsync(conn, tx, r.SubAccountId, day, payable);
            if (settle is not null) { lines.AddRange(settle.Lines); payable -= settle.Total; }
            if (req.To == "CASH") { if (payable > 0) lines.Add(PostingLine.Cr(CashGl, payable, await LedgerService.DrawerAsync(conn, tx, ctx.UserId, ctx.BranchId))); }
            else if (req.To == "SB")
            {
                var sb = await SavingsAsync(conn, tx, r.MemberId) ?? throw new DomainException("VALIDATION", "the member has no active savings account");
                if (payable > 0) lines.Add(PostingLine.Cr(sb.Gl, payable, sb.AccountNo));
            }
            else throw new DomainException("VALIDATION", "pay out in cash or to the member's savings account");
            var voucher = await LedgerService.PostAsync(conn, tx, ctx.BranchId, day, req.To == "CASH" ? VoucherTypes.Payment : VoucherTypes.Transfer,
                "RD_CLOSE", $"RD {r.AccountNo} closed ({(q.Type == "MATURITY" ? "matured" : "early")}): ₹{r.Balance:0.00} with interest ₹{interest:0.00}",
                req.IdempotencyKey, ctx.UserId, lines);
            await conn.ExecuteAsync(
                """
                UPDATE rd_account SET status = 'CLOSED', closed_on = @day, closure_type = @type, interest_paid = @interest, close_voucher_id = @v
                 WHERE sub_account_id = @id
                """, new { day, type = q.Type, interest, v = voucher.Id, id = r.SubAccountId }, tx);
            await conn.ExecuteAsync("UPDATE sub_account SET status = 'CLOSED', closed_on = @day WHERE id = @id", new { day, id = r.SubAccountId }, tx);
            if (settle is not null) await Loans.DepositLoanService.SettledAsync(conn, tx, ctx, settle, day, voucher.Id, voucher.VoucherNo);
            await Audit.WriteAsync(conn, tx, ctx, "RD_CLOSED", "voucher", voucher.VoucherNo,
                new { AccountNo = r.AccountNo, type = q.Type, deposited = r.Balance, interest, payable, to = req.To });
            return new RdCloseResult(voucher.Id, voucher.VoucherNo, payable);
        });
    }

    // ---------------- Register ----------------

    public static async Task<RdListResult> ListAsync(NpgsqlConnection conn, RequestContext ctx, RdListQuery query)
    {
        ctx.Require("member.view");
        var day = await DayAsync(conn, null, ctx.BranchId);
        var all = (await conn.QueryAsync<Row>(Select + " WHERE s.branch_id = @b ORDER BY s.account_no", new { b = ctx.BranchId })).ToList();
        var items = all.Select(r =>
        {
            var d = DuesOf(r, day);
            return (Row: r, Item: new RdListItem(r.AccountNo, r.MemberId, r.MemberNo, r.MemberName, r.MemberNameKn, r.SchemeCode, r.Instalment, r.Months,
                r.Rate, r.OpenedOn, r.MaturityDate, r.MaturityAmount, r.InstalmentsPaid, d.DueCount, r.Status == "ACTIVE" ? d.Missed : 0,
                d.Blocked, r.Balance, r.Status, r.ClosedOn, r.ClosureType));
        }).ToList();
        bool Active(RdListItem i) => i.Status == "ACTIVE";
        bool Matured(RdListItem i) => Active(i) && day >= i.MaturityDate;
        bool Due(RdListItem i) => Active(i) && !Matured(i) && i.Missed > 0;
        var view = (query.View ?? "ACTIVE").ToUpperInvariant();
        var q = query.Q?.Trim();
        var shown = items.Select(x => x.Item).Where(i => view switch
            {
                "DUE" => Due(i),
                "DEFAULT" => Active(i) && !Matured(i) && i.Missed >= all.First(r => r.AccountNo == i.AccountNo).MaxMissed,
                "MATURED" => Matured(i),
                "CLOSED" => i.Status == "CLOSED",
                "ALL" => true,
                _ => Active(i),
            })
            .Where(i => string.IsNullOrEmpty(query.Scheme) || i.SchemeCode == query.Scheme)
            .Where(i => string.IsNullOrEmpty(q) || i.AccountNo.Contains(q, StringComparison.OrdinalIgnoreCase) || i.MemberNo.Contains(q, StringComparison.OrdinalIgnoreCase)
                        || i.MemberName.Contains(q, StringComparison.OrdinalIgnoreCase) || (i.MemberNameKn ?? "").Contains(q))
            .OrderByDescending(i => view == "DUE" || view == "DEFAULT" ? i.Missed : 0).ThenBy(i => view == "MATURED" ? i.MaturityDate.DayNumber : 0).ThenBy(i => i.AccountNo)
            .ToList();
        var active = items.Select(x => x.Item).Where(Active).ToList();
        return new RdListResult(shown, shown.Count, shown.Sum(i => i.Balance), active.Where(i => !Matured(i)).Sum(i => i.Instalment), day,
            active.Count, active.Count(Due), items.Count(x => Active(x.Item) && !Matured(x.Item) && x.Item.Missed >= x.Row.MaxMissed),
            active.Count(Matured), items.Count(x => x.Item.Status == "CLOSED"));
    }
}

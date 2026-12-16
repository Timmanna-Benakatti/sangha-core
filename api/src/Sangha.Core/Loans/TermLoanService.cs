using System.Text.Json;
using Dapper;
using Npgsql;
using Sangha.Core.Common;
using Sangha.Core.Data;
using Sangha.Core.Ledger;

namespace Sangha.Core.Loans;

public sealed record LnScheme(string Code, string NameEn, string NameKn, string ProductCode, string InterestGl, decimal Rate, decimal PenalRate,
    decimal MinAmount, decimal MaxAmount, int MaxMonths, int MinSureties, int MaxSureties, decimal ProcessingPct, decimal ProcessingMin, bool IsActive, int Sort);

public sealed record LnQuoteInput(long MemberId, string SchemeCode, decimal Amount, int Months, IReadOnlyList<long>? Sureties);
public sealed record LnSuretyCheck(long MemberId, string MemberNo, string Name, string? NameKn, string? Phone, int Guarantees, string? Problem);
public sealed record LnQuote(string SchemeCode, decimal Amount, int Months, decimal Rate, decimal Emi, decimal TotalInterest, decimal ProcessingFee,
    decimal NetPayout, IReadOnlyList<EmiRow> Schedule, IReadOnlyList<LnSuretyCheck> Sureties, int MinSureties, int MaxSureties, string? Problem);
public sealed record LnApplyInput(long MemberId, string SchemeCode, decimal Amount, int Months, string Purpose, IReadOnlyList<long> Sureties,
    string DisburseTo, string? Remarks, string IdempotencyKey);
public sealed record LnApplyResult(long Id, string Status, string? AccountNo, long? RequestId, string? VoucherNo);
public sealed record LnPayInput(decimal Amount, string Via, string IdempotencyKey);
public sealed record LnCloseInput(string Via, string IdempotencyKey);
public sealed record LnPayResult(long VoucherId, string VoucherNo, decimal Penal, decimal Interest, decimal Principal, decimal Outstanding, bool Closed);
public sealed record LnScheduleRow(int Seq, DateOnly DueOn, decimal Emi, decimal Interest, decimal Principal, decimal Balance, decimal PrincipalPaid, string Status);
public sealed record LnTxn(long VoucherId, string VoucherNo, DateTimeOffset PostedAt, DateOnly BusinessDate, string Kind, decimal Principal,
    decimal Interest, decimal Penal, decimal Fees, string By, bool Reversed);
public sealed record LnView(long Id, string? AccountNo, string Status, long MemberId, string MemberNo, string MemberName, string? MemberNameKn,
    string SchemeCode, string SchemeNameEn, string SchemeNameKn, string Purpose, DateOnly AppliedOn, DateOnly? SanctionedOn, decimal Amount, int Months,
    decimal Rate, decimal PenalRate, decimal Emi, decimal ProcessingFee, string DisburseTo, DateOnly? FirstDue, DateOnly? LastDue, decimal Outstanding,
    decimal PrincipalRepaid, decimal InterestPaid, decimal PenalPaid, DateOnly? ClosedOn, string? Remarks, long? RequestId, long? OpenVoucherId,
    string? OpenVoucherNo, long? CloseVoucherId, string? CloseVoucherNo, string CreatedBy, string? SanctionedBy, DateOnly BusinessDate,
    TermDues? Dues, IReadOnlyList<LnSuretyCheck> Sureties, IReadOnlyList<LnScheduleRow> Schedule, IReadOnlyList<LnTxn> Transactions);
public sealed record LnListItem(long Id, string? AccountNo, long MemberId, string MemberNo, string MemberName, string? MemberNameKn, string SchemeCode,
    string Status, DateOnly AppliedOn, DateOnly? SanctionedOn, decimal Amount, int Months, decimal Emi, decimal Outstanding, decimal OverduePrincipal,
    int EmisOverdue, int DaysOverdue, decimal DueNow, DateOnly? LastDue, string Sureties);
public sealed record LnList(IReadOnlyList<LnListItem> Items, int Count, decimal TotalOutstanding, decimal TotalOverdue, DateOnly BusinessDate,
    int Pending, int Active, int Overdue, int Npa, int Closed);
public sealed record LnReminder(long LoanId, long MemberId, short BranchId, string AccountNo, DateOnly? NextDueOn, decimal NextEmi, int DaysOverdue, decimal DueNow);
public sealed record LnGuarantee(long LoanId, string? AccountNo, string Status, string BorrowerName, string BorrowerNo, decimal Outstanding, int DaysOverdue);

/// <summary>
/// Member loans with sureties: application (with the schedule and the sureties checked), sanction by the manager in Approvals,
/// monthly repayment with penal interest on late instalments, and closing at any time.
/// </summary>
public static class TermLoanService
{
    public const string RequestKind = "TERM_LOAN";
    private const string PenalGl = "4201";
    private const string ProcessingGl = "4402";
    private const string CashGl = "3102";
    /// <summary>Overdue this long counts as a non-performing asset under the co-operative audit rules.</summary>
    public const int NpaDays = 90;

    // ---------------- Schemes ----------------

    private const string SchemeSql =
        """
        SELECT code AS "Code", name_en AS "NameEn", name_kn AS "NameKn", product_code AS "ProductCode", interest_gl AS "InterestGl", rate AS "Rate",
               penal_rate AS "PenalRate", min_amount AS "MinAmount", max_amount AS "MaxAmount", max_months AS "MaxMonths", min_sureties AS "MinSureties",
               max_sureties AS "MaxSureties", processing_pct AS "ProcessingPct", processing_min AS "ProcessingMin", is_active AS "IsActive", sort::int AS "Sort"
          FROM ln_scheme
        """;

    public static async Task<IReadOnlyList<LnScheme>> SchemesAsync(NpgsqlConnection conn, NpgsqlTransaction? tx = null) =>
        (await conn.QueryAsync<LnScheme>(SchemeSql + " ORDER BY sort, code", transaction: tx)).ToList();

    public static async Task<LnScheme> SaveSchemeAsync(NpgsqlConnection conn, RequestContext ctx, string? code, LnScheme s)
    {
        ctx.Require("settings.edit");
        var key = (code ?? s.Code ?? "").Trim().ToUpperInvariant();
        if (!System.Text.RegularExpressions.Regex.IsMatch(key, "^[A-Z0-9]{2,10}$")) throw new DomainException("VALIDATION", "code must be 2-10 letters or digits");
        if (string.IsNullOrWhiteSpace(s.NameEn) || string.IsNullOrWhiteSpace(s.NameKn)) throw new DomainException("VALIDATION", "names in English and Kannada are required");
        if (s.Rate is <= 0 or >= 36) throw new DomainException("VALIDATION", "rate must be between 0 and 36");
        if (s.MaxAmount < s.MinAmount || s.MinAmount <= 0) throw new DomainException("VALIDATION", "check the smallest and largest amounts");
        if (s.MaxMonths is < 1 or > 240) throw new DomainException("VALIDATION", "tenure must be 1 to 240 months");
        if (s.MinSureties < 0 || s.MaxSureties < s.MinSureties || s.MaxSureties > 5) throw new DomainException("VALIDATION", "check the number of sureties");
        if (s.ProductCode is not ("SL" or "VL")) throw new DomainException("VALIDATION", "the loan ledger must be SL (surety loans) or VL (vehicle loans)");
        var interestGl = s.ProductCode == "VL" ? "4103" : "4102";
        await conn.InTransactionAsync(async tx =>
        {
            var exists = await conn.ExecuteScalarAsync<bool>("SELECT EXISTS (SELECT 1 FROM ln_scheme WHERE code = @key)", new { key }, tx);
            if (code is null && exists) throw DomainException.Conflict("SCHEME_EXISTS", "A scheme with this code already exists");
            if (code is not null && !exists) throw DomainException.NotFound("Loan scheme");
            await conn.ExecuteAsync(
                """
                INSERT INTO ln_scheme (code, name_en, name_kn, product_code, interest_gl, rate, penal_rate, min_amount, max_amount, max_months,
                                       min_sureties, max_sureties, processing_pct, processing_min, is_active, sort)
                VALUES (@key, @NameEn, @NameKn, @ProductCode, @interestGl, @Rate, @PenalRate, @MinAmount, @MaxAmount, @MaxMonths,
                        @MinSureties, @MaxSureties, @ProcessingPct, @ProcessingMin, @IsActive, @Sort)
                ON CONFLICT (code) DO UPDATE SET name_en = excluded.name_en, name_kn = excluded.name_kn, product_code = excluded.product_code,
                    interest_gl = excluded.interest_gl, rate = excluded.rate, penal_rate = excluded.penal_rate, min_amount = excluded.min_amount,
                    max_amount = excluded.max_amount, max_months = excluded.max_months, min_sureties = excluded.min_sureties,
                    max_sureties = excluded.max_sureties, processing_pct = excluded.processing_pct, processing_min = excluded.processing_min,
                    is_active = excluded.is_active, sort = excluded.sort
                """, new
                {
                    key, NameEn = s.NameEn.Trim(), NameKn = s.NameKn.Trim(), s.ProductCode, interestGl, s.Rate, s.PenalRate, s.MinAmount, s.MaxAmount,
                    s.MaxMonths, s.MinSureties, s.MaxSureties, s.ProcessingPct, s.ProcessingMin, s.IsActive, Sort = (short)s.Sort,
                }, tx);
            await Audit.WriteAsync(conn, tx, ctx, "SETTING_CHANGED", "ln_scheme", key, new { section = "LOAN_SCHEME", s.Rate, s.MaxAmount, s.MaxMonths, s.IsActive });
            return 0;
        });
        return (await SchemesAsync(conn)).First(x => x.Code == key);
    }

    // ---------------- Application ----------------

    private static async Task<DateOnly> DayAsync(NpgsqlConnection conn, NpgsqlTransaction? tx, short branchId) =>
        await conn.QuerySingleOrDefaultAsync<DateOnly?>(
            "SELECT business_date FROM business_day WHERE branch_id = @b ORDER BY (state = 'OPEN') DESC, business_date DESC LIMIT 1",
            new { b = branchId }, tx) ?? DateOnly.FromDateTime(DateTime.Today);

    private static async Task<int> SuretyLimitAsync(NpgsqlConnection conn, NpgsqlTransaction? tx, string productCode)
    {
        var rules = await conn.ExecuteScalarAsync<string?>("SELECT rules::text FROM product WHERE code = @c", new { c = productCode }, tx) ?? "{}";
        using var doc = JsonDocument.Parse(rules);
        return doc.RootElement.TryGetProperty("max_sureties_per_member", out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt32() : 2;
    }

    /// <summary>Each proposed surety: an active member, not the borrower, standing for fewer running loans than the limit, and not behind on their own loans.</summary>
    private static async Task<List<LnSuretyCheck>> CheckSuretiesAsync(NpgsqlConnection conn, NpgsqlTransaction? tx, long borrowerId,
        IReadOnlyList<long> ids, int limit, long? exceptLoan, DateOnly day)
    {
        var list = new List<LnSuretyCheck>();
        foreach (var id in ids.Distinct())
        {
            var m = await conn.QuerySingleOrDefaultAsync<(long Id, string MemberNo, string NameEn, string? NameKn, string? Phone, string Status)?>(
                "SELECT id, member_no, name_en, name_kn, phone, status FROM member WHERE id = @id", new { id }, tx);
            if (m is null) { list.Add(new LnSuretyCheck(id, "", "", null, null, 0, "Member not found")); continue; }
            var x = m.Value;
            var guarantees = await conn.ExecuteScalarAsync<int>(
                """
                SELECT count(*)::int FROM ln_surety s JOIN ln_loan l ON l.id = s.loan_id
                 WHERE s.member_id = @id AND l.status IN ('PENDING', 'ACTIVE') AND (@except::bigint IS NULL OR l.id <> @except::bigint)
                """, new { id, except = exceptLoan }, tx);
            string? problem = x.Id == borrowerId ? "The borrower cannot stand surety for their own loan"
                : x.Status != "ACTIVE" ? "Not an active member"
                : guarantees >= limit ? $"Already surety for {guarantees} running loans (the limit is {limit})"
                : null;
            list.Add(new LnSuretyCheck(x.Id, x.MemberNo, x.NameEn, x.NameKn, x.Phone, guarantees, problem));
        }
        return list;
    }

    private static async Task<LnQuote> BuildQuoteAsync(NpgsqlConnection conn, NpgsqlTransaction? tx, LnQuoteInput req, DateOnly day, long? exceptLoan = null)
    {
        var s = (await SchemesAsync(conn, tx)).FirstOrDefault(x => x.Code == req.SchemeCode && x.IsActive) ?? throw new DomainException("VALIDATION", "choose a loan scheme");
        var schedule = TermLoanMath.Schedule(req.Amount, s.Rate, Math.Max(1, req.Months), day);
        var fee = s.ProcessingPct <= 0 ? 0 : Math.Max(s.ProcessingMin, TermLoanMath.Round(req.Amount * s.ProcessingPct / 100m));
        var sureties = await CheckSuretiesAsync(conn, tx, req.MemberId, req.Sureties ?? [], await SuretyLimitAsync(conn, tx, s.ProductCode), exceptLoan, day);
        string? problem = req.Amount < s.MinAmount ? $"The smallest loan in this scheme is ₹{s.MinAmount:0}"
            : req.Amount > s.MaxAmount ? $"The largest loan in this scheme is ₹{s.MaxAmount:0}"
            : req.Amount != Math.Round(req.Amount, 0) ? "Enter the amount in whole rupees"
            : req.Months < 1 || req.Months > s.MaxMonths ? $"Repay over 1 to {s.MaxMonths} months"
            : sureties.FirstOrDefault(x => x.Problem is not null) is { } bad ? $"{bad.Name}: {bad.Problem}"
            : sureties.Count < s.MinSureties ? $"This scheme needs at least {s.MinSureties} sureties"
            : sureties.Count > s.MaxSureties ? $"This scheme allows at most {s.MaxSureties} sureties"
            : null;
        return new LnQuote(s.Code, req.Amount, req.Months, s.Rate, TermLoanMath.Emi(req.Amount, s.Rate, Math.Max(1, req.Months)),
            schedule.Sum(r => r.Interest), fee, req.Amount - fee, schedule, sureties, s.MinSureties, s.MaxSureties, problem);
    }

    public static async Task<LnQuote> QuoteAsync(NpgsqlConnection conn, RequestContext ctx, LnQuoteInput req)
    {
        ctx.Require("member.view");
        return await BuildQuoteAsync(conn, null, req, await DayAsync(conn, null, ctx.BranchId));
    }

    public static async Task<LnApplyResult> ApplyAsync(NpgsqlConnection conn, RequestContext ctx, LnApplyInput req)
    {
        ctx.Require("txn.post");
        if (string.IsNullOrWhiteSpace(req.IdempotencyKey)) throw new DomainException("VALIDATION", "idempotencyKey is required");
        if (string.IsNullOrWhiteSpace(req.Purpose)) throw new DomainException("VALIDATION", "write what the loan is for");
        if (req.DisburseTo is not ("CASH" or "SB")) throw new DomainException("VALIDATION", "pay the loan in cash or into the member's savings");
        return await conn.InTransactionAsync(async tx =>
        {
            var existing = await conn.QuerySingleOrDefaultAsync<(long Id, string Status)?>(
                "SELECT l.id, l.status FROM ln_loan l LEFT JOIN txn_request r ON r.id = l.request_id LEFT JOIN voucher v ON v.id = l.open_voucher_id " +
                "WHERE r.payload->>'idempotencyKey' = @k OR v.idempotency_key = @k LIMIT 1", new { k = req.IdempotencyKey }, tx);
            if (existing is { } e) return new LnApplyResult(e.Id, e.Status, null, null, null);
            var day = await LedgerService.OpenDayAsync(conn, tx, ctx.BranchId);
            var member = await conn.QuerySingleOrDefaultAsync<(long Id, string NameEn, string Status, short Branch)>(
                "SELECT id, name_en, status, home_branch_id FROM member WHERE id = @id FOR UPDATE", new { id = req.MemberId }, tx);
            if (member.NameEn is null) throw DomainException.NotFound("Member");
            if (member.Status != "ACTIVE") throw DomainException.Conflict("MEMBER_NOT_ACTIVE", "This member is not active");
            if (member.Branch != ctx.BranchId) throw new DomainException("OTHER_BRANCH_MEMBER", "Give the loan at the member's home branch");
            var q = await BuildQuoteAsync(conn, tx, new LnQuoteInput(member.Id, req.SchemeCode, req.Amount, req.Months, req.Sureties), day);
            if (q.Problem is not null) throw new DomainException("NOT_ELIGIBLE", q.Problem);
            if (req.DisburseTo == "SB" && !await conn.ExecuteScalarAsync<bool>(
                    "SELECT EXISTS (SELECT 1 FROM sub_account s JOIN product p ON p.id = s.product_id WHERE s.member_id = @m AND p.kind = 'SAVINGS' AND s.status = 'ACTIVE')",
                    new { m = member.Id }, tx))
                throw new DomainException("VALIDATION", "the member has no active savings account");
            var drawer = req.DisburseTo == "CASH" ? await LedgerService.DrawerAsync(conn, tx, ctx.UserId, ctx.BranchId) : null;

            var id = await conn.ExecuteScalarAsync<long>(
                """
                INSERT INTO ln_loan (branch_id, scheme_code, member_id, purpose, applied_on, amount, months, rate, penal_rate, emi, processing_fee,
                                     disburse_to, remarks, created_by)
                SELECT @b, code, @m, @purpose, @day, @amount, @months, rate, penal_rate, @emi, @fee, @to, @remarks, @u FROM ln_scheme WHERE code = @scheme
                RETURNING id
                """, new
                {
                    b = ctx.BranchId, m = member.Id, purpose = req.Purpose.Trim(), day, amount = req.Amount, months = req.Months, emi = q.Emi, fee = q.ProcessingFee,
                    to = req.DisburseTo, remarks = string.IsNullOrWhiteSpace(req.Remarks) ? null : req.Remarks.Trim(), u = ctx.UserId, scheme = q.SchemeCode,
                }, tx);
            var seq = 0;
            foreach (var s in q.Sureties)
                await conn.ExecuteAsync("INSERT INTO ln_surety (loan_id, member_id, seq) VALUES (@id, @m, @seq)", new { id, m = s.MemberId, seq = (short)++seq }, tx);

            if (ctx.Can("loan.sanction"))
            {
                var v = await SanctionAsync(conn, tx, ctx, id, ctx.UserId, drawer, req.IdempotencyKey, day, null);
                return new LnApplyResult(id, "ACTIVE", v.AccountNo, null, v.Voucher.VoucherNo);
            }
            var requestId = await conn.ExecuteScalarAsync<long>(
                """
                INSERT INTO txn_request (branch_id, kind, payload, amount, reason, maker_id)
                VALUES (@b, @kind, @payload::jsonb, @amount, @reason, @maker) RETURNING id
                """, new
                {
                    b = ctx.BranchId, kind = RequestKind, amount = req.Amount, maker = ctx.UserId,
                    payload = JsonSerializer.Serialize(new { loanId = id, memberId = member.Id, drawer, idempotencyKey = req.IdempotencyKey }),
                    reason = $"{q.SchemeCode} loan: {req.Months} months, EMI ₹{q.Emi:0}; sureties {string.Join(", ", q.Sureties.Select(x => x.Name))}; for {req.Purpose.Trim()}",
                }, tx);
            await conn.ExecuteAsync("UPDATE ln_loan SET request_id = @requestId WHERE id = @id", new { requestId, id }, tx);
            await Audit.WriteAsync(conn, tx, ctx, "LOAN_APPLIED", "member", member.Id.ToString(), new { amount = req.Amount, scheme = q.SchemeCode, requestId });
            return new LnApplyResult(id, "PENDING", null, requestId, null);
        });
    }

    public static async Task<PostedVoucher> ApproveAsync(NpgsqlConnection conn, NpgsqlTransaction tx, RequestContext ctx, string payload, long makerId)
    {
        ctx.Require("loan.sanction");
        using var doc = JsonDocument.Parse(payload);
        var p = doc.RootElement;
        var drawer = p.TryGetProperty("drawer", out var d) && d.ValueKind == JsonValueKind.String ? d.GetString() : null;
        var day = await LedgerService.OpenDayAsync(conn, tx, ctx.BranchId);
        return (await SanctionAsync(conn, tx, ctx, p.GetProperty("loanId").GetInt64(), makerId, drawer, p.GetProperty("idempotencyKey").GetString()!, day, ctx.UserId)).Voucher;
    }

    public static Task RejectAsync(NpgsqlConnection conn, NpgsqlTransaction tx, long requestId) =>
        conn.ExecuteAsync("UPDATE ln_loan SET status = 'REJECTED' WHERE request_id = @requestId AND status = 'PENDING'", new { requestId }, tx);

    /// <summary>Pays the loan out: the loan account is opened, the fee kept, and the rest paid in cash or to savings. The schedule runs from today.</summary>
    private static async Task<(PostedVoucher Voucher, string AccountNo)> SanctionAsync(NpgsqlConnection conn, NpgsqlTransaction tx, RequestContext ctx,
        long loanId, long makerId, string? drawer, string key, DateOnly day, long? checkerId)
    {
        var l = await conn.QuerySingleOrDefaultAsync<(long MemberId, string Status, decimal Amount, decimal Fee, string To, int Months, string MemberName,
            string ProductCode, string Scheme, decimal Rate)>(
            """
            SELECT l.member_id, l.status, l.amount, l.processing_fee, l.disburse_to, l.months, m.name_en, sc.product_code, l.scheme_code, l.rate
              FROM ln_loan l JOIN member m ON m.id = l.member_id JOIN ln_scheme sc ON sc.code = l.scheme_code
             WHERE l.id = @loanId AND l.branch_id = @b FOR UPDATE OF l
            """, new { loanId, b = ctx.BranchId }, tx);
        if (l.Status is null) throw DomainException.NotFound("Loan");
        if (l.Status != "PENDING") throw DomainException.Conflict("NOT_PENDING", $"This loan is already {l.Status}");
        var product = await conn.QuerySingleAsync<(short Id, string Prefix, string Gl)>(
            "SELECT id, account_prefix, control_gl_code FROM product WHERE code = @c", new { c = l.ProductCode }, tx);
        var subId = await conn.ExecuteScalarAsync<long>(
            """
            INSERT INTO sub_account (account_no, branch_id, owner_type, member_id, product_id, owner_name, control_gl_code, opened_on)
            VALUES (next_account_no(@prefix, @b), @b, 'MEMBER', @m, @p, @owner, @gl, @day) RETURNING id
            """, new { prefix = product.Prefix, b = ctx.BranchId, m = l.MemberId, p = product.Id, owner = l.MemberName, gl = product.Gl, day }, tx);
        var no = await conn.ExecuteScalarAsync<string>("SELECT account_no FROM sub_account WHERE id = @subId", new { subId }, tx);
        var net = l.Amount - l.Fee;
        var lines = new List<PostingLine> { PostingLine.Dr(product.Gl, l.Amount, no) };
        if (l.Fee > 0) lines.Add(PostingLine.Cr(ProcessingGl, l.Fee));
        if (l.To == "CASH") lines.Add(PostingLine.Cr(CashGl, net, drawer ?? await LedgerService.DrawerAsync(conn, tx, makerId, ctx.BranchId)));
        else
        {
            var sb = await conn.QuerySingleAsync<(string AccountNo, string Gl)>(
                "SELECT s.account_no, s.control_gl_code FROM sub_account s JOIN product p ON p.id = s.product_id WHERE s.member_id = @m AND p.kind = 'SAVINGS' AND s.status = 'ACTIVE' ORDER BY s.id LIMIT 1",
                new { m = l.MemberId }, tx);
            lines.Add(PostingLine.Cr(sb.Gl, net, sb.AccountNo));
        }
        var voucher = await LedgerService.PostAsync(conn, tx, ctx.BranchId, day, l.To == "CASH" ? VoucherTypes.Payment : VoucherTypes.Transfer, "LN_DISBURSE",
            $"Loan {no} ({l.Scheme}) paid: ₹{l.Amount:0.00} over {l.Months} months at {l.Rate:0.00}%", key, makerId, lines, checkerId);
        await conn.ExecuteAsync(
            """
            UPDATE ln_loan SET status = 'ACTIVE', sub_account_id = @subId, sanctioned_on = @day, first_due = @first, last_due = @last, outstanding = amount,
                   accrued_till = @day, open_voucher_id = @v, sanctioned_by = @u
             WHERE id = @loanId
            """, new { subId, day, first = day.AddMonths(1), last = day.AddMonths(l.Months), v = voucher.Id, u = ctx.UserId, loanId }, tx);
        await LinkAsync(conn, tx, loanId, voucher.Id);
        await Audit.WriteAsync(conn, tx, ctx, "LOAN_SANCTIONED", "voucher", voucher.VoucherNo, new { AccountNo = no, amount = l.Amount, months = l.Months, rate = l.Rate });
        return (voucher, no!);
    }

    // ---------------- Repayment ----------------

    private sealed record Row(long Id, short BranchId, string? AccountNo, string Status, long MemberId, string MemberNo, string MemberName, string? MemberNameKn,
        string SchemeCode, string SchemeNameEn, string SchemeNameKn, string InterestGl, string LoanGl, string Purpose, DateOnly AppliedOn, DateOnly? SanctionedOn,
        decimal Amount, int Months, decimal Rate, decimal PenalRate, decimal Emi, decimal ProcessingFee, string DisburseTo, DateOnly? FirstDue, DateOnly? LastDue,
        decimal Outstanding, decimal PrincipalRepaid, DateOnly? AccruedTill, decimal InterestCarry, decimal PenalCarry, decimal InterestPaid, decimal PenalPaid,
        DateOnly? ClosedOn, string? Remarks, long? RequestId, long? OpenVoucherId, string? OpenVoucherNo, long? CloseVoucherId, string? CloseVoucherNo,
        string CreatedBy, string? SanctionedBy);

    private const string Select =
        """
        SELECT l.id AS "Id", l.branch_id AS "BranchId", s.account_no AS "AccountNo", l.status AS "Status", l.member_id AS "MemberId", m.member_no AS "MemberNo",
               m.name_en AS "MemberName", m.name_kn AS "MemberNameKn", l.scheme_code AS "SchemeCode", sc.name_en AS "SchemeNameEn", sc.name_kn AS "SchemeNameKn",
               sc.interest_gl AS "InterestGl", p.control_gl_code AS "LoanGl", l.purpose AS "Purpose", l.applied_on AS "AppliedOn", l.sanctioned_on AS "SanctionedOn",
               l.amount AS "Amount", l.months AS "Months", l.rate AS "Rate", l.penal_rate AS "PenalRate", l.emi AS "Emi", l.processing_fee AS "ProcessingFee",
               l.disburse_to AS "DisburseTo", l.first_due AS "FirstDue", l.last_due AS "LastDue", l.outstanding AS "Outstanding",
               l.principal_repaid AS "PrincipalRepaid", l.accrued_till AS "AccruedTill", l.interest_carry AS "InterestCarry", l.penal_carry AS "PenalCarry",
               l.interest_paid AS "InterestPaid", l.penal_paid AS "PenalPaid", l.closed_on AS "ClosedOn", l.remarks AS "Remarks", l.request_id AS "RequestId",
               l.open_voucher_id AS "OpenVoucherId", ov.voucher_no AS "OpenVoucherNo", l.close_voucher_id AS "CloseVoucherId", cv.voucher_no AS "CloseVoucherNo",
               coalesce(cu.full_name, cu.username) AS "CreatedBy", coalesce(su.full_name, su.username) AS "SanctionedBy"
          FROM ln_loan l
          JOIN member m ON m.id = l.member_id
          JOIN ln_scheme sc ON sc.code = l.scheme_code
          JOIN product p ON p.code = sc.product_code
          LEFT JOIN sub_account s ON s.id = l.sub_account_id
          LEFT JOIN voucher ov ON ov.id = l.open_voucher_id
          LEFT JOIN voucher cv ON cv.id = l.close_voucher_id
          JOIN app_user cu ON cu.id = l.created_by
          LEFT JOIN app_user su ON su.id = l.sanctioned_by
        """;

    private static IReadOnlyList<EmiRow> ScheduleOf(Row l) =>
        TermLoanMath.Schedule(l.Amount, l.Rate, l.Months, l.SanctionedOn ?? l.AppliedOn);

    private static TermDues DuesOf(Row l, DateOnly day) =>
        TermLoanMath.Dues(ScheduleOf(l), l.Outstanding, l.PrincipalRepaid, l.Rate, l.PenalRate, l.AccruedTill ?? day, l.InterestCarry, l.PenalCarry, day);

    /// <summary>Running member loans with their next instalment and arrears on a day: for reminders.</summary>
    public static async Task<IReadOnlyList<LnReminder>> RemindersAsync(NpgsqlConnection conn, DateOnly day) =>
        (await conn.QueryAsync<Row>(Select + " WHERE l.status = 'ACTIVE'"))
            .Select(l => { var d = DuesOf(l, day); return new LnReminder(l.Id, l.MemberId, l.BranchId, l.AccountNo!, d.NextDueOn, d.NextEmi, d.DaysOverdue, d.DueNow); })
            .ToList();

    public static Task<LnPayResult> PayAsync(NpgsqlConnection conn, RequestContext ctx, long id, LnPayInput req)
    {
        ctx.Require("txn.post");
        if (req.Amount <= 0 || req.Amount != Math.Round(req.Amount, 2)) throw new DomainException("VALIDATION", "enter the amount paid");
        return CollectAsync(conn, ctx, id, req.Via, req.IdempotencyKey, closing: false, req.Amount);
    }

    public static Task<LnPayResult> CloseAsync(NpgsqlConnection conn, RequestContext ctx, long id, LnCloseInput req)
    {
        ctx.Require("txn.post");
        return CollectAsync(conn, ctx, id, req.Via, req.IdempotencyKey, closing: true, null);
    }

    private static async Task<LnPayResult> CollectAsync(NpgsqlConnection conn, RequestContext ctx, long id, string via, string key, bool closing, decimal? amount)
    {
        if (string.IsNullOrWhiteSpace(key)) throw new DomainException("VALIDATION", "idempotencyKey is required");
        if (via is not ("CASH" or "SB")) throw new DomainException("VALIDATION", "take the money in cash or from the member's savings");
        return await conn.InTransactionAsync(async tx =>
        {
            var replay = await conn.QuerySingleOrDefaultAsync<(long Id, string No)>("SELECT id, voucher_no FROM voucher WHERE idempotency_key = @k", new { k = key }, tx);
            if (replay.No is not null)
            {
                var st = await conn.QuerySingleAsync<(decimal Outstanding, string Status)>("SELECT outstanding, status FROM ln_loan WHERE id = @id", new { id }, tx);
                return new LnPayResult(replay.Id, replay.No, 0, 0, 0, st.Outstanding, st.Status == "CLOSED");
            }
            var day = await LedgerService.OpenDayAsync(conn, tx, ctx.BranchId);
            var l = await conn.QuerySingleOrDefaultAsync<Row>(Select + " WHERE l.id = @id AND l.branch_id = @b FOR UPDATE OF l", new { id, b = ctx.BranchId }, tx)
                    ?? throw DomainException.NotFound("Loan");
            if (l.Status != "ACTIVE") throw DomainException.Conflict("NOT_ACTIVE", "This loan is not running");
            var dues = DuesOf(l, day);
            var pay = closing ? dues.ToClose : amount!.Value;
            if (!closing && pay >= dues.ToClose) throw new DomainException("USE_CLOSE", $"₹{pay:0.00} clears the loan; use Close loan");
            var split = TermLoanMath.Split(pay, dues);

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
            if (split.Penal > 0) lines.Add(PostingLine.Cr(PenalGl, split.Penal));
            if (split.Interest > 0) lines.Add(PostingLine.Cr(l.InterestGl, split.Interest));
            if (split.Principal > 0) lines.Add(PostingLine.Cr(l.LoanGl, split.Principal, l.AccountNo));
            var voucher = await LedgerService.PostAsync(conn, tx, ctx.BranchId, day, via == "CASH" ? VoucherTypes.Receipt : VoucherTypes.Transfer,
                closing ? "LN_CLOSE" : "LN_REPAY", closing ? $"Loan {l.AccountNo} closed" : $"Loan {l.AccountNo} instalment", key, ctx.UserId, lines);
            await conn.ExecuteAsync(
                """
                UPDATE ln_loan SET outstanding = outstanding - @principal, principal_repaid = principal_repaid + @principal, accrued_till = @day,
                       interest_carry = @interestLeft, penal_carry = @penalLeft, interest_paid = interest_paid + @interest, penal_paid = penal_paid + @penal,
                       status = CASE WHEN @closing THEN 'CLOSED' ELSE status END, closed_on = CASE WHEN @closing THEN @day ELSE closed_on END,
                       close_voucher_id = CASE WHEN @closing THEN @v ELSE close_voucher_id END
                 WHERE id = @id
                """, new
                {
                    principal = split.Principal, day, interestLeft = closing ? 0 : dues.Interest - split.Interest, penalLeft = closing ? 0 : dues.Penal - split.Penal,
                    interest = split.Interest, penal = split.Penal, closing, v = voucher.Id, id,
                }, tx);
            await LinkAsync(conn, tx, id, voucher.Id);
            await Audit.WriteAsync(conn, tx, ctx, closing ? "LOAN_CLOSED" : "LOAN_PAYMENT", "voucher", voucher.VoucherNo,
                new { AccountNo = l.AccountNo, amount = pay, principal = split.Principal, interest = split.Interest, penal = split.Penal });
            return new LnPayResult(voucher.Id, voucher.VoucherNo, split.Penal, split.Interest, split.Principal, l.Outstanding - split.Principal, closing);
        });
    }

    // ---------------- Reading ----------------

    private static async Task<List<LnSuretyCheck>> SuretiesOfAsync(NpgsqlConnection conn, long loanId) =>
        (await conn.QueryAsync<LnSuretyCheck>(
            """
            SELECT m.id AS "MemberId", m.member_no AS "MemberNo", m.name_en AS "Name", m.name_kn AS "NameKn", m.phone AS "Phone",
                   (SELECT count(*)::int FROM ln_surety x JOIN ln_loan y ON y.id = x.loan_id WHERE x.member_id = m.id AND y.status IN ('PENDING', 'ACTIVE')) AS "Guarantees",
                   NULL::text AS "Problem"
              FROM ln_surety s JOIN member m ON m.id = s.member_id WHERE s.loan_id = @loanId ORDER BY s.seq
            """, new { loanId })).ToList();

    private sealed record TxnRow(long VoucherId, string VoucherNo, DateTime PostedAt, DateOnly BusinessDate, string EventCode, bool IsReversal, bool Reversed,
        decimal Loan, decimal Interest, decimal Penal, decimal Fees, string By);

    public static async Task<LnView> GetAsync(NpgsqlConnection conn, RequestContext ctx, long id)
    {
        ctx.Require("member.view");
        var day = await DayAsync(conn, null, ctx.BranchId);
        var l = await conn.QuerySingleOrDefaultAsync<Row>(Select + " WHERE l.id = @id AND l.branch_id = @b", new { id, b = ctx.BranchId }) ?? throw DomainException.NotFound("Loan");
        var schedule = ScheduleOf(l);
        // Principal repaid covers the instalments in order
        var covered = l.PrincipalRepaid;
        var rows = schedule.Select(r =>
        {
            var paid = Math.Min(covered, r.Principal);
            covered -= paid;
            var status = l.Status is "PENDING" or "REJECTED" ? "PLANNED" : l.Status == "CLOSED" || paid >= r.Principal ? "PAID"
                : r.DueOn < day ? (paid > 0 ? "PART_OVERDUE" : "OVERDUE") : r.DueOn == day ? "DUE" : paid > 0 ? "PART_PAID" : "UPCOMING";
            return new LnScheduleRow(r.Seq, r.DueOn, r.Emi, r.Interest, r.Principal, r.Balance, paid, status);
        }).ToList();
        var txns = l.AccountNo is null ? [] : (await conn.QueryAsync<TxnRow>(
            """
            WITH acct AS (SELECT id FROM sub_account WHERE account_no = @a)
            SELECT v.id AS "VoucherId", v.voucher_no AS "VoucherNo", v.posted_at AS "PostedAt", v.business_date AS "BusinessDate", v.event_code AS "EventCode",
                   v.reverses_voucher_id IS NOT NULL AS "IsReversal", EXISTS (SELECT 1 FROM voucher r WHERE r.reverses_voucher_id = v.id) AS "Reversed",
                   coalesce((SELECT sum(x.debit - x.credit) FROM voucher_line x, acct WHERE x.voucher_id = v.id AND x.sub_account_id = acct.id), 0) AS "Loan",
                   coalesce((SELECT sum(x.credit - x.debit) FROM voucher_line x WHERE x.voucher_id = v.id AND x.gl_code = @ig), 0) AS "Interest",
                   coalesce((SELECT sum(x.credit - x.debit) FROM voucher_line x WHERE x.voucher_id = v.id AND x.gl_code = '4201'), 0) AS "Penal",
                   coalesce((SELECT sum(x.credit - x.debit) FROM voucher_line x WHERE x.voucher_id = v.id AND x.gl_code = '4402'), 0) AS "Fees",
                   coalesce(u.full_name, u.username) AS "By"
              FROM voucher v JOIN app_user u ON u.id = v.maker_id
             WHERE v.id IN (SELECT voucher_id FROM ln_voucher WHERE loan_id = @loanId)
             ORDER BY v.posted_at, v.id
            """, new { a = l.AccountNo, ig = l.InterestGl, loanId = l.Id })).Select(r => new LnTxn(r.VoucherId, r.VoucherNo, new DateTimeOffset(DateTime.SpecifyKind(r.PostedAt, DateTimeKind.Utc)),
                r.BusinessDate, r.IsReversal ? "REVERSAL" : r.EventCode switch { "LN_DISBURSE" => "DISBURSE", "LN_REPAY" => "PAYMENT", "LN_CLOSE" => "CLOSURE", _ => r.EventCode },
                r.Loan, r.Interest, r.Penal, r.Fees, r.By, r.Reversed)).ToList();
        return new LnView(l.Id, l.AccountNo, l.Status, l.MemberId, l.MemberNo, l.MemberName, l.MemberNameKn, l.SchemeCode, l.SchemeNameEn, l.SchemeNameKn, l.Purpose,
            l.AppliedOn, l.SanctionedOn, l.Amount, l.Months, l.Rate, l.PenalRate, l.Emi, l.ProcessingFee, l.DisburseTo, l.FirstDue, l.LastDue, l.Outstanding,
            l.PrincipalRepaid, l.InterestPaid, l.PenalPaid, l.ClosedOn, l.Remarks, l.RequestId, l.OpenVoucherId, l.OpenVoucherNo, l.CloseVoucherId, l.CloseVoucherNo,
            l.CreatedBy, l.SanctionedBy, day, l.Status == "ACTIVE" ? DuesOf(l, day) : null, await SuretiesOfAsync(conn, l.Id), rows, txns);
    }

    public static async Task<LnList> ListAsync(NpgsqlConnection conn, RequestContext ctx, string? view, string? q)
    {
        ctx.Require("member.view");
        var day = await DayAsync(conn, null, ctx.BranchId);
        var rows = (await conn.QueryAsync<Row>(Select + " WHERE l.branch_id = @b ORDER BY l.id DESC", new { b = ctx.BranchId })).ToList();
        var names = (await conn.QueryAsync<(long LoanId, string Name)>(
            "SELECT s.loan_id, string_agg(m.name_en, ', ' ORDER BY s.seq) FROM ln_surety s JOIN member m ON m.id = s.member_id GROUP BY s.loan_id"))
            .ToDictionary(x => x.LoanId, x => x.Name);
        var items = rows.Select(l =>
        {
            var d = l.Status == "ACTIVE" ? DuesOf(l, day) : null;
            return new LnListItem(l.Id, l.AccountNo, l.MemberId, l.MemberNo, l.MemberName, l.MemberNameKn, l.SchemeCode, l.Status, l.AppliedOn, l.SanctionedOn,
                l.Amount, l.Months, l.Emi, l.Outstanding, d?.OverduePrincipal ?? 0, d?.EmisOverdue ?? 0, d?.DaysOverdue ?? 0, d?.DueNow ?? 0, l.LastDue,
                names.GetValueOrDefault(l.Id, ""));
        }).ToList();
        var v = (view ?? "ACTIVE").ToUpperInvariant();
        var term = q?.Trim();
        var shown = items.Where(i => v switch
            {
                "PENDING" => i.Status == "PENDING",
                "OVERDUE" => i.Status == "ACTIVE" && i.EmisOverdue > 0,
                "NPA" => i.Status == "ACTIVE" && i.DaysOverdue > NpaDays,
                "CLOSED" => i.Status is "CLOSED" or "REJECTED",
                "ALL" => true,
                _ => i.Status == "ACTIVE",
            })
            .Where(i => string.IsNullOrEmpty(term) || (i.AccountNo ?? "").Contains(term, StringComparison.OrdinalIgnoreCase)
                        || i.MemberNo.Contains(term, StringComparison.OrdinalIgnoreCase) || i.MemberName.Contains(term, StringComparison.OrdinalIgnoreCase)
                        || i.Sureties.Contains(term, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(i => v is "OVERDUE" or "NPA" ? i.DaysOverdue : 0).ToList();
        var active = items.Where(i => i.Status == "ACTIVE").ToList();
        return new LnList(shown, shown.Count, shown.Sum(i => i.Outstanding), shown.Sum(i => i.OverduePrincipal), day, items.Count(i => i.Status == "PENDING"),
            active.Count, active.Count(i => i.EmisOverdue > 0), active.Count(i => i.DaysOverdue > NpaDays), items.Count(i => i.Status is "CLOSED" or "REJECTED"));
    }

    /// <summary>Loans a member stands surety for, so staff see the exposure before accepting them again.</summary>
    public static async Task<IReadOnlyList<LnGuarantee>> GuaranteesAsync(NpgsqlConnection conn, RequestContext ctx, long memberId)
    {
        ctx.Require("member.view");
        var day = await DayAsync(conn, null, ctx.BranchId);
        var ids = (await conn.QueryAsync<long>("SELECT loan_id FROM ln_surety WHERE member_id = @memberId", new { memberId })).ToList();
        var list = new List<LnGuarantee>();
        foreach (var id in ids)
        {
            var l = await conn.QuerySingleAsync<Row>(Select + " WHERE l.id = @id", new { id });
            if (l.Status is "CLOSED" or "REJECTED") continue;
            var d = l.Status == "ACTIVE" ? DuesOf(l, day) : null;
            list.Add(new LnGuarantee(l.Id, l.AccountNo, l.Status, l.MemberName, l.MemberNo, l.Outstanding, d?.DaysOverdue ?? 0));
        }
        return list;
    }

    /// <summary>Links a voucher to its loan, so the loan's history finds it even when no line touches the loan account.</summary>
    private static Task LinkAsync(NpgsqlConnection conn, NpgsqlTransaction tx, long loanId, long voucherId) =>
        conn.ExecuteAsync("INSERT INTO ln_voucher (loan_id, voucher_id) VALUES (@loanId, @voucherId) ON CONFLICT DO NOTHING", new { loanId, voucherId }, tx);
}

using Dapper;
using Npgsql;
using Sangha.Core.Common;
using Sangha.Core.Loans;

namespace Sangha.Core.Reports;

// ---------------------------------------------------------------------------
// Demand, collection and balance (DCB) register of member loans, and the
// statement of all of one member's accounts.
// ---------------------------------------------------------------------------

/// <summary>
/// One loan in the DCB register. Demand is principal falling due by the schedule; interest is charged on actual days,
/// so it is shown as collected rather than demanded.
/// </summary>
public sealed record DcbRow(long LoanId, string AccountNo, long MemberId, string MemberNo, string MemberName, string? MemberNameKn,
    string? Phone, string SchemeCode, string SchemeNameEn, string SchemeNameKn, decimal Amount, decimal Emi, DateOnly SanctionedOn,
    decimal OutstandingStart, decimal Disbursed, decimal ArrearsStart, decimal CurrentDemand, decimal TotalDemand,
    decimal PrincipalCollected, decimal AgainstDemand, decimal Advance, decimal InterestCollected, decimal PenalCollected,
    decimal OverdueEnd, int DaysOverdue, decimal OutstandingEnd, decimal? RecoveryPct, string Status);

public sealed record DcbTotals(decimal OutstandingStart, decimal Disbursed, decimal ArrearsStart, decimal CurrentDemand, decimal TotalDemand,
    decimal PrincipalCollected, decimal AgainstDemand, decimal Advance, decimal InterestCollected, decimal PenalCollected,
    decimal OverdueEnd, decimal OutstandingEnd, decimal? RecoveryPct, int Loans, int OverdueLoans, int NpaLoans);

public sealed record DcbGroup(string SchemeCode, string SchemeNameEn, string SchemeNameKn, IReadOnlyList<DcbRow> Rows, DcbTotals Totals);

public sealed record DcbRegister(DateOnly From, DateOnly To, bool AllBranches, IReadOnlyList<DcbGroup> Groups, DcbTotals Totals);

public sealed record StatementEntry(DateOnly Date, long VoucherId, string VoucherNo, string EventCode, string? Narration,
    decimal Debit, decimal Credit, decimal Balance);

/// <summary>Balances are shown in the account's natural direction: what the sangha owes the member for shares and deposits, what the member owes for loans.</summary>
public sealed record StatementAccount(string AccountNo, string Kind, string ProductCode, string ProductNameEn, string ProductNameKn,
    string Status, DateOnly OpenedOn, DateOnly? ClosedOn, bool IsLoan, decimal Opening, decimal Closing, IReadOnlyList<StatementEntry> Entries);

public sealed record StatementGuarantee(long LoanId, string? AccountNo, string BorrowerName, string? BorrowerNameKn, string BorrowerNo,
    decimal Outstanding, string Status);

public sealed record MemberStatement(DateOnly From, DateOnly To, long MemberId, string MemberNo, string NameEn, string? NameKn,
    string? Phone, string? AddressEn, string? AddressKn, string Status, IReadOnlyList<StatementAccount> Accounts,
    IReadOnlyList<StatementGuarantee> Guarantees, decimal TotalHeld, decimal TotalOwed);

public static class LoanMemberReports
{
    public const int NpaDays = TermLoanService.NpaDays;

    public static async Task<DcbRegister> DcbAsync(NpgsqlConnection conn, RequestContext ctx, DateOnly from, DateOnly to, bool allBranches)
    {
        ctx.Require("report.view");
        if (allBranches && ctx.Role is not ("ADMIN" or "MANAGER" or "AUDITOR"))
            throw DomainException.Forbidden("Only managers and auditors can see all branches together");
        if (to < from) throw new DomainException("BAD_PERIOD", "The period ends before it starts");

        var loans = (await conn.QueryAsync<LoanRow>(
            """
            SELECT l.id AS "Id", s.account_no AS "AccountNo", l.member_id AS "MemberId", m.member_no AS "MemberNo", m.name_en AS "MemberName",
                   m.name_kn AS "MemberNameKn", m.phone AS "Phone", l.scheme_code AS "SchemeCode", sc.name_en AS "SchemeNameEn", sc.name_kn AS "SchemeNameKn",
                   sc.sort AS "Sort", l.amount AS "Amount", l.emi AS "Emi", l.rate AS "Rate", l.months AS "Months", l.sanctioned_on AS "SanctionedOn",
                   l.status AS "Status", l.closed_on AS "ClosedOn"
              FROM ln_loan l
              JOIN sub_account s ON s.id = l.sub_account_id
              JOIN member m      ON m.id = l.member_id
              JOIN ln_scheme sc  ON sc.code = l.scheme_code
             WHERE l.status IN ('ACTIVE', 'CLOSED') AND l.sanctioned_on <= @to AND (l.closed_on IS NULL OR l.closed_on >= @from)
               AND (@all OR l.branch_id = @b)
             ORDER BY sc.sort, s.account_no
            """, new { all = allBranches, b = ctx.BranchId, from, to })).ToList();

        var ids = loans.Select(l => l.Id).ToArray();
        var moves = (await conn.QueryAsync<MoveRow>(
            """
            SELECT lv.loan_id AS "LoanId", v.business_date AS "Date", v.event_code AS "EventCode",
                   coalesce(sum(vl.debit - vl.credit) FILTER (WHERE vl.sub_account_id = l.sub_account_id), 0) AS "Loan",
                   coalesce(sum(vl.credit - vl.debit) FILTER (WHERE vl.gl_code = sc.interest_gl), 0) AS "Interest",
                   coalesce(sum(vl.credit - vl.debit) FILTER (WHERE vl.gl_code = '4201'), 0) AS "Penal"
              FROM ln_voucher lv
              JOIN ln_loan l    ON l.id = lv.loan_id
              JOIN ln_scheme sc ON sc.code = l.scheme_code
              JOIN voucher v    ON v.id = lv.voucher_id AND v.business_date <= @to
              JOIN voucher_line vl ON vl.voucher_id = v.id
             WHERE lv.loan_id = ANY(@ids)
             GROUP BY lv.loan_id, v.id
            """, new { ids, to })).ToLookup(m => m.LoanId);

        var rows = loans.Select(l => Row(l, moves[l.Id].ToList(), from, to)).ToList();
        var groups = rows.GroupBy(r => r.SchemeCode)
            .Select(g => new DcbGroup(g.Key, g.First().SchemeNameEn, g.First().SchemeNameKn, g.ToList(), Totals(g.ToList()))).ToList();
        return new DcbRegister(from, to, allBranches, groups, Totals(rows));
    }

    private static DcbRow Row(LoanRow l, List<MoveRow> moves, DateOnly from, DateOnly to)
    {
        decimal Out(DateOnly d) => moves.Where(m => m.Date <= d).Sum(m => m.Loan);
        var before = from.AddDays(-1);
        var outStart = Out(before);
        var outEnd = Out(to);
        var inPeriod = moves.Where(m => m.Date >= from).ToList();
        var disbursed = inPeriod.Where(m => m.Loan > 0).Sum(m => m.Loan);
        var collected = outStart + disbursed - outEnd;

        var schedule = TermLoanMath.Schedule(l.Amount, l.Rate, l.Months, l.SanctionedOn);
        decimal DueBy(DateOnly d) => schedule.Where(r => r.DueOn <= d).Sum(r => r.Principal);
        decimal PaidBy(DateOnly d) => d < l.SanctionedOn ? 0 : l.Amount - Out(d);

        var arrears = Math.Max(0, DueBy(before) - PaidBy(before));
        var dueInPeriod = schedule.Where(r => r.DueOn >= from && r.DueOn <= to).Sum(r => r.Principal);
        // A loan cleared early has nothing more to demand
        var totalDemand = Math.Min(arrears + dueInPeriod, outStart + disbursed);
        var current = Math.Max(0, totalDemand - arrears);
        var against = Math.Min(Math.Max(0, collected), totalDemand);
        var overdue = Math.Min(Math.Max(0, DueBy(to) - PaidBy(to)), outEnd);

        // Days since the oldest instalment that is not fully paid
        var days = 0;
        if (overdue > 0)
        {
            var paid = PaidBy(to); decimal cum = 0;
            foreach (var r in schedule)
            {
                cum += r.Principal;
                if (cum > paid) { days = to.DayNumber - r.DueOn.DayNumber; break; }
            }
        }
        var status = outEnd == 0 ? "CLOSED" : days > NpaDays ? "NPA" : overdue > 0 ? "OVERDUE" : "REGULAR";

        return new DcbRow(l.Id, l.AccountNo, l.MemberId, l.MemberNo, l.MemberName, l.MemberNameKn, l.Phone, l.SchemeCode, l.SchemeNameEn, l.SchemeNameKn,
            l.Amount, l.Emi, l.SanctionedOn, outStart, disbursed, arrears, current, totalDemand, collected, against, Math.Max(0, collected - against),
            inPeriod.Sum(m => m.Interest), inPeriod.Sum(m => m.Penal), overdue, days, outEnd,
            totalDemand > 0 ? Math.Round(against * 100 / totalDemand, 1) : null, status);
    }

    private static DcbTotals Totals(IReadOnlyList<DcbRow> r)
    {
        var demand = r.Sum(x => x.TotalDemand); var against = r.Sum(x => x.AgainstDemand);
        return new DcbTotals(r.Sum(x => x.OutstandingStart), r.Sum(x => x.Disbursed), r.Sum(x => x.ArrearsStart), r.Sum(x => x.CurrentDemand), demand,
            r.Sum(x => x.PrincipalCollected), against, r.Sum(x => x.Advance), r.Sum(x => x.InterestCollected), r.Sum(x => x.PenalCollected),
            r.Sum(x => x.OverdueEnd), r.Sum(x => x.OutstandingEnd), demand > 0 ? Math.Round(against * 100 / demand, 1) : null,
            r.Count, r.Count(x => x.Status is "OVERDUE" or "NPA"), r.Count(x => x.Status == "NPA"));
    }

    // -----------------------------------------------------------------------
    // Member statement
    // -----------------------------------------------------------------------

    public static async Task<MemberStatement> MemberStatementAsync(NpgsqlConnection conn, RequestContext ctx, long memberId, DateOnly from, DateOnly to)
    {
        ctx.Require("member.view");
        if (to < from) throw new DomainException("BAD_PERIOD", "The period ends before it starts");
        var m = await conn.QuerySingleOrDefaultAsync<MemberRow>(
            """
            SELECT id AS "Id", member_no AS "MemberNo", name_en AS "NameEn", name_kn AS "NameKn", phone AS "Phone",
                   address_en AS "AddressEn", address_kn AS "AddressKn", status AS "Status"
              FROM member WHERE id = @memberId
            """, new { memberId }) ?? throw DomainException.NotFound("No such member");

        var accounts = (await conn.QueryAsync<AccountRow>(
            """
            SELECT s.id AS "Id", s.account_no AS "AccountNo", p.kind AS "Kind", p.code AS "ProductCode", p.name_en AS "ProductNameEn", p.name_kn AS "ProductNameKn",
                   s.status AS "Status", s.opened_on AS "OpenedOn", s.closed_on AS "ClosedOn", g.normal_balance = 'D' AS "IsLoan"
              FROM sub_account s
              JOIN product p    ON p.id = s.product_id
              JOIN gl_account g ON g.code = s.control_gl_code
             WHERE s.member_id = @memberId AND s.opened_on <= @to AND (s.closed_on IS NULL OR s.closed_on >= @from)
             ORDER BY CASE p.kind WHEN 'SHARE' THEN 1 WHEN 'SAVINGS' THEN 2 WHEN 'FIXED' THEN 3 WHEN 'RECURRING' THEN 4 WHEN 'PIGMY' THEN 5 ELSE 6 END, s.account_no
            """, new { memberId, from, to })).ToList();

        var ids = accounts.Select(a => a.Id).ToArray();
        var lines = (await conn.QueryAsync<LineRow>(
            """
            SELECT vl.sub_account_id AS "AccountId", v.business_date AS "Date", v.id AS "VoucherId", v.voucher_no AS "VoucherNo",
                   v.event_code AS "EventCode", v.narration AS "Narration", sum(vl.debit) AS "Debit", sum(vl.credit) AS "Credit"
              FROM voucher_line vl JOIN voucher v ON v.id = vl.voucher_id
             WHERE vl.sub_account_id = ANY(@ids) AND v.business_date <= @to
             GROUP BY vl.sub_account_id, v.id
             ORDER BY v.business_date, v.id
            """, new { ids, to })).ToLookup(l => l.AccountId);

        var list = accounts.Select(a =>
        {
            // Natural direction: loans grow with debits, shares and deposits with credits
            decimal Sign(LineRow r) => a.IsLoan ? r.Debit - r.Credit : r.Credit - r.Debit;
            var all = lines[a.Id].ToList();
            var opening = all.Where(r => r.Date < from).Sum(Sign);
            var running = opening;
            var entries = all.Where(r => r.Date >= from).Select(r =>
            {
                running += Sign(r);
                return new StatementEntry(r.Date, r.VoucherId, r.VoucherNo, r.EventCode, r.Narration, r.Debit, r.Credit, running);
            }).ToList();
            return new StatementAccount(a.AccountNo, a.Kind, a.ProductCode, a.ProductNameEn, a.ProductNameKn, a.Status, a.OpenedOn, a.ClosedOn,
                a.IsLoan, opening, running, entries);
        }).ToList();

        var guarantees = (await conn.QueryAsync<StatementGuarantee>(
            """
            SELECT l.id AS "LoanId", s.account_no AS "AccountNo", m.name_en AS "BorrowerName", m.name_kn AS "BorrowerNameKn", m.member_no AS "BorrowerNo",
                   l.outstanding AS "Outstanding", l.status AS "Status"
              FROM ln_surety su
              JOIN ln_loan l ON l.id = su.loan_id
              JOIN member m  ON m.id = l.member_id
              LEFT JOIN sub_account s ON s.id = l.sub_account_id
             WHERE su.member_id = @memberId AND l.status IN ('PENDING', 'ACTIVE')
             ORDER BY l.id
            """, new { memberId })).ToList();

        return new MemberStatement(from, to, m.Id, m.MemberNo, m.NameEn, m.NameKn, m.Phone, m.AddressEn, m.AddressKn, m.Status, list, guarantees,
            list.Where(a => !a.IsLoan).Sum(a => a.Closing), list.Where(a => a.IsLoan).Sum(a => a.Closing));
    }

    private sealed record LoanRow(long Id, string AccountNo, long MemberId, string MemberNo, string MemberName, string? MemberNameKn, string? Phone,
        string SchemeCode, string SchemeNameEn, string SchemeNameKn, short Sort, decimal Amount, decimal Emi, decimal Rate, int Months,
        DateOnly SanctionedOn, string Status, DateOnly? ClosedOn);
    private sealed record MoveRow(long LoanId, DateOnly Date, string EventCode, decimal Loan, decimal Interest, decimal Penal);
    private sealed record MemberRow(long Id, string MemberNo, string NameEn, string? NameKn, string? Phone, string? AddressEn, string? AddressKn, string Status);
    private sealed record AccountRow(long Id, string AccountNo, string Kind, string ProductCode, string ProductNameEn, string ProductNameKn,
        string Status, DateOnly OpenedOn, DateOnly? ClosedOn, bool IsLoan);
    private sealed record LineRow(long AccountId, DateOnly Date, long VoucherId, string VoucherNo, string EventCode, string? Narration, decimal Debit, decimal Credit);
}

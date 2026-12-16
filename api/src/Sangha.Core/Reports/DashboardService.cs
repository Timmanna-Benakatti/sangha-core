using Dapper;
using Npgsql;
using Sangha.Core.Common;

namespace Sangha.Core.Reports;

// The landing page: one look at the day and the sangha. "Cash in" and "cash out" are the
// cashier-drawer lines (GL 3102), so they agree with the cash counted at day end. Cash moved between
// the safe and the drawers (morning issue, day-end handover) is not money in or out, so it is left out.

public sealed record DashboardDay(DateOnly Date, string State, string? OpenedBy, bool IsToday);
public sealed record CashTotals(decimal In, decimal Out, decimal Net, int Vouchers, int NewMembers, int Closures);
public sealed record EventAmount(string EventCode, decimal Amount, int Count);
public sealed record NamedAmount(string NameEn, string NameKn, decimal Amount);
public sealed record TrendPoint(DateOnly Date, decimal In, decimal Out);
public sealed record BranchRow(long BranchId, string NameEn, string NameKn, string? DayState, decimal In, decimal Out, int NewMembers, int ActiveMembers);
public sealed record StaffRow(string Name, int Vouchers, decimal In, decimal Out);
public sealed record Position(int ActiveMembers, int ClosedMembers, int MembersThisMonth, decimal ShareCapital, decimal Savings,
    int SavingsAccounts, decimal CashInDrawers);
public sealed record Attention(int PendingApprovals, int PendingClosures, int NoNominee, int NoPhoto, int NoAadhaar);
public sealed record RecentVoucher(long VoucherId, string VoucherNo, string EventCode, DateTime PostedAt, decimal Amount, string Direction,
    string? MemberNo, string? MemberName, string MakerName, bool Reversed);

public sealed record Dashboard(bool AllBranches, string ScopeNameEn, string ScopeNameKn, DashboardDay Day, CashTotals Today,
    IReadOnlyList<EventAmount> InBy, IReadOnlyList<EventAmount> OutBy, IReadOnlyList<NamedAmount> ChargesToday,
    IReadOnlyList<TrendPoint> Trend, IReadOnlyList<BranchRow> Branches, IReadOnlyList<StaffRow> Staff,
    Position Position, Attention Attention, IReadOnlyList<RecentVoucher> Recent);

public static class DashboardService
{
    private const int TrendDays = 30;

    public static async Task<Dashboard> GetAsync(NpgsqlConnection conn, RequestContext ctx, DateOnly? date, bool allBranches)
    {
        if (!ctx.Can("txn.post") && !ctx.Can("report.view") && !ctx.Can("member.view")) throw DomainException.Forbidden();
        if (allBranches && !(ctx.Can("report.consolidated") || ctx.Role is "ADMIN" or "MANAGER" or "AUDITOR"))
            throw DomainException.Forbidden("Only managers and auditors can see all branches together");
        short? branch = allBranches ? null : ctx.BranchId;

        // The day shown: the date asked for, else this branch's open day, else its last day
        var day = await conn.QuerySingleOrDefaultAsync<(DateOnly Date, string State, string? OpenedBy)?>(
            """
            SELECT d.business_date, d.state, coalesce(u.full_name, u.username)
              FROM business_day d LEFT JOIN app_user u ON u.id = d.opened_by
             WHERE d.branch_id = @branchId AND (@date::date IS NULL OR d.business_date = @date::date)
             ORDER BY (d.state = 'OPEN') DESC, d.business_date DESC
             LIMIT 1
            """, new { branchId = ctx.BranchId, date });
        var businessDate = date ?? day?.Date ?? DateOnly.FromDateTime(DateTime.Today);
        var dayInfo = new DashboardDay(businessDate, day?.State ?? "NONE", day?.OpenedBy,
            businessDate == DateOnly.FromDateTime(DateTime.Today));

        var args = new { branch, date = businessDate, from = businessDate.AddDays(-(TrendDays - 1)), monthStart = new DateOnly(businessDate.Year, businessDate.Month, 1) };
        const string cashLines =
            """
            FROM voucher v JOIN voucher_line vl ON vl.voucher_id = v.id AND vl.gl_code = '3102' AND v.event_code NOT IN ('CASH_ISSUE', 'CASH_HANDOVER')
             WHERE (@branch::smallint IS NULL OR v.branch_id = @branch::smallint)
            """;

        var totals = await conn.QuerySingleAsync<(decimal In, decimal Out, int Vouchers)>(
            "SELECT coalesce(sum(vl.debit), 0), coalesce(sum(vl.credit), 0), count(DISTINCT v.id)::int " + cashLines +
            " AND v.business_date = @date", args);
        var newMembers = await conn.ExecuteScalarAsync<int>(
            "SELECT count(*)::int FROM member WHERE joined_on = @date AND (@branch::smallint IS NULL OR home_branch_id = @branch::smallint)", args);
        var closures = await conn.ExecuteScalarAsync<int>(
            "SELECT count(*)::int FROM member WHERE closed_on = @date AND (@branch::smallint IS NULL OR home_branch_id = @branch::smallint)", args);

        var byEvent = (await conn.QueryAsync<(string EventCode, decimal In, decimal Out, int Count)>(
            "SELECT v.event_code, sum(vl.debit), sum(vl.credit), count(DISTINCT v.id)::int " + cashLines +
            " AND v.business_date = @date GROUP BY v.event_code", args)).ToList();

        var charges = (await conn.QueryAsync<NamedAmount>(
            """
            SELECT ac.name_en AS "NameEn", ac.name_kn AS "NameKn", sum(vl.credit) AS "Amount"
              FROM voucher v
              JOIN voucher_line vl ON vl.voucher_id = v.id AND vl.sub_account_id IS NULL
              JOIN admission_charge ac ON ac.gl_code = vl.gl_code
             WHERE v.event_code = 'MEMBER_ADMISSION' AND v.business_date = @date
               AND (@branch::smallint IS NULL OR v.branch_id = @branch::smallint)
             GROUP BY ac.name_en, ac.name_kn, ac.sort ORDER BY ac.sort
            """, args)).ToList();

        var trendRows = (await conn.QueryAsync<(DateOnly Date, decimal In, decimal Out)>(
            "SELECT v.business_date, sum(vl.debit), sum(vl.credit) " + cashLines +
            " AND v.business_date BETWEEN @from AND @date GROUP BY v.business_date", args)).ToDictionary(r => r.Date);
        var trend = Enumerable.Range(0, TrendDays).Select(i => args.from.AddDays(i))
            .Select(d => trendRows.TryGetValue(d, out var r) ? new TrendPoint(d, r.In, r.Out) : new TrendPoint(d, 0, 0)).ToList();

        var branches = (await conn.QueryAsync<BranchRow>(
            """
            SELECT b.id::bigint AS "BranchId", b.name_en AS "NameEn", b.name_kn AS "NameKn",
                   (SELECT d.state FROM business_day d WHERE d.branch_id = b.id AND d.business_date = @date) AS "DayState",
                   coalesce((SELECT sum(vl.debit) FROM voucher v JOIN voucher_line vl ON vl.voucher_id = v.id AND vl.gl_code = '3102' AND v.event_code NOT IN ('CASH_ISSUE', 'CASH_HANDOVER')
                              WHERE v.branch_id = b.id AND v.business_date = @date), 0) AS "In",
                   coalesce((SELECT sum(vl.credit) FROM voucher v JOIN voucher_line vl ON vl.voucher_id = v.id AND vl.gl_code = '3102' AND v.event_code NOT IN ('CASH_ISSUE', 'CASH_HANDOVER')
                              WHERE v.branch_id = b.id AND v.business_date = @date), 0) AS "Out",
                   (SELECT count(*)::int FROM member m WHERE m.home_branch_id = b.id AND m.joined_on = @date) AS "NewMembers",
                   (SELECT count(*)::int FROM member m WHERE m.home_branch_id = b.id AND m.status = 'ACTIVE') AS "ActiveMembers"
              FROM branch b
             WHERE b.status = 'ACTIVE' AND (@branch::smallint IS NULL OR b.id = @branch::smallint)
             ORDER BY b.is_head_office DESC, b.name_en
            """, args)).ToList();

        var staff = (await conn.QueryAsync<StaffRow>(
            """
            SELECT coalesce(u.full_name, u.username) AS "Name", count(DISTINCT v.id)::int AS "Vouchers",
                   coalesce(sum(vl.debit), 0) AS "In", coalesce(sum(vl.credit), 0) AS "Out"
              FROM voucher v
              JOIN app_user u ON u.id = v.maker_id
              JOIN voucher_line vl ON vl.voucher_id = v.id AND vl.gl_code = '3102' AND v.event_code NOT IN ('CASH_ISSUE', 'CASH_HANDOVER')
             WHERE v.business_date = @date AND (@branch::smallint IS NULL OR v.branch_id = @branch::smallint)
             GROUP BY coalesce(u.full_name, u.username)
             ORDER BY 3 DESC
            """, args)).ToList();

        var position = await conn.QuerySingleAsync<Position>(
            """
            SELECT
              (SELECT count(*)::int FROM member WHERE status = 'ACTIVE' AND (@branch::smallint IS NULL OR home_branch_id = @branch::smallint)) AS "ActiveMembers",
              (SELECT count(*)::int FROM member WHERE status = 'CLOSED' AND (@branch::smallint IS NULL OR home_branch_id = @branch::smallint)) AS "ClosedMembers",
              (SELECT count(*)::int FROM member WHERE joined_on BETWEEN @monthStart AND @date AND (@branch::smallint IS NULL OR home_branch_id = @branch::smallint)) AS "MembersThisMonth",
              (SELECT coalesce(sum(ab.balance), 0) FROM account_balance ab JOIN sub_account s ON s.id = ab.sub_account_id JOIN product p ON p.id = s.product_id
                WHERE p.kind = 'SHARE' AND (@branch::smallint IS NULL OR s.branch_id = @branch::smallint)) AS "ShareCapital",
              (SELECT coalesce(sum(ab.balance), 0) FROM account_balance ab JOIN sub_account s ON s.id = ab.sub_account_id JOIN product p ON p.id = s.product_id
                WHERE p.kind = 'SAVINGS' AND (@branch::smallint IS NULL OR s.branch_id = @branch::smallint)) AS "Savings",
              (SELECT count(*)::int FROM sub_account s JOIN product p ON p.id = s.product_id
                WHERE p.kind = 'SAVINGS' AND s.status = 'ACTIVE' AND (@branch::smallint IS NULL OR s.branch_id = @branch::smallint)) AS "SavingsAccounts",
              (SELECT coalesce(sum(ab.balance), 0) FROM account_balance ab JOIN sub_account s ON s.id = ab.sub_account_id
                WHERE s.owner_type = 'TELLER' AND (@branch::smallint IS NULL OR s.branch_id = @branch::smallint)) AS "CashInDrawers"
            """, args);

        var attention = await conn.QuerySingleAsync<Attention>(
            """
            SELECT
              (SELECT count(*)::int FROM txn_request WHERE status = 'PENDING' AND (@branch::smallint IS NULL OR branch_id = @branch::smallint)) AS "PendingApprovals",
              (SELECT count(*)::int FROM txn_request WHERE status = 'PENDING' AND kind = 'MEMBER_CLOSURE' AND (@branch::smallint IS NULL OR branch_id = @branch::smallint)) AS "PendingClosures",
              (SELECT count(*)::int FROM member m WHERE m.status = 'ACTIVE' AND (@branch::smallint IS NULL OR m.home_branch_id = @branch::smallint)
                  AND NOT EXISTS (SELECT 1 FROM member_family f WHERE f.member_id = m.id AND f.is_nominee)) AS "NoNominee",
              (SELECT count(*)::int FROM member m WHERE m.status = 'ACTIVE' AND (@branch::smallint IS NULL OR m.home_branch_id = @branch::smallint)
                  AND NOT EXISTS (SELECT 1 FROM member_document d WHERE d.member_id = m.id AND d.kind = 'PHOTO')) AS "NoPhoto",
              (SELECT count(*)::int FROM member m WHERE m.status = 'ACTIVE' AND (@branch::smallint IS NULL OR m.home_branch_id = @branch::smallint)
                  AND m.aadhaar_last4 IS NULL) AS "NoAadhaar"
            """, args);

        var recent = (await conn.QueryAsync<RecentVoucher>(
            """
            SELECT v.id AS "VoucherId", v.voucher_no AS "VoucherNo", v.event_code AS "EventCode", v.posted_at AS "PostedAt",
                   greatest(vl.debit, vl.credit) AS "Amount", CASE WHEN vl.debit > 0 THEN 'IN' ELSE 'OUT' END AS "Direction",
                   m.member_no AS "MemberNo", m.name_en AS "MemberName", coalesce(u.full_name, u.username) AS "MakerName",
                   EXISTS (SELECT 1 FROM voucher r WHERE r.reverses_voucher_id = v.id) AS "Reversed"
              FROM voucher v
              JOIN voucher_line vl ON vl.voucher_id = v.id AND vl.gl_code = '3102' AND v.event_code NOT IN ('CASH_ISSUE', 'CASH_HANDOVER')
              JOIN app_user u ON u.id = v.maker_id
              LEFT JOIN LATERAL (SELECT mm.member_no, mm.name_en FROM voucher_line l2 JOIN sub_account s ON s.id = l2.sub_account_id
                                  JOIN member mm ON mm.id = s.member_id WHERE l2.voucher_id = v.id LIMIT 1) m ON true
             WHERE v.business_date = @date AND (@branch::smallint IS NULL OR v.branch_id = @branch::smallint)
             ORDER BY v.id DESC
             LIMIT 8
            """, args)).ToList();

        var scope = allBranches
            ? ("All branches", "ಎಲ್ಲ ಶಾಖೆಗಳು")
            : await conn.QuerySingleAsync<(string, string)>("SELECT name_en, name_kn FROM branch WHERE id = @id", new { id = ctx.BranchId });

        return new Dashboard(allBranches, scope.Item1, scope.Item2, dayInfo,
            new CashTotals(totals.In, totals.Out, totals.In - totals.Out, totals.Vouchers, newMembers, closures),
            byEvent.Where(e => e.In > 0).Select(e => new EventAmount(e.EventCode, e.In, e.Count)).OrderByDescending(e => e.Amount).ToList(),
            byEvent.Where(e => e.Out > 0).Select(e => new EventAmount(e.EventCode, e.Out, e.Count)).OrderByDescending(e => e.Amount).ToList(),
            charges, trend, branches, staff, position, attention, recent);
    }
}

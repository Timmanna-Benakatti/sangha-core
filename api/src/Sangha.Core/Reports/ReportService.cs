using Dapper;
using Npgsql;
using Sangha.Core.Common;

namespace Sangha.Core.Reports;

public sealed record TrialBalanceRow(string GlCode, string NameEn, string NameKn, decimal Debit, decimal Credit);

public sealed record TrialBalance(DateTime AsOf, IReadOnlyList<TrialBalanceRow> Rows, decimal TotalDebit, decimal TotalCredit);

public sealed record VoucherLineDto(string GlCode, string GlNameEn, string GlNameKn, string? AccountNo, decimal Debit, decimal Credit);

public sealed record VoucherDto(long Id, string VoucherNo, DateOnly BusinessDate, string VoucherType, string EventCode,
    string? Narration, string MakerName, string? CheckerName, string? ReversesVoucherNo, IReadOnlyList<VoucherLineDto> Lines);

public static class ReportService
{
    public static async Task<TrialBalance> TrialBalanceAsync(NpgsqlConnection conn, RequestContext ctx, bool consolidated)
    {
        ctx.Require("report.view");
        if (consolidated && !ctx.Can("report.consolidated") && ctx.Role is not ("ADMIN" or "MANAGER" or "AUDITOR"))
            throw DomainException.Forbidden("Only managers and auditors can see all branches together");

        var rows = (await conn.QueryAsync<TrialBalanceRow>(
            """
            SELECT code AS "GlCode", min(name_en) AS "NameEn", min(name_kn) AS "NameKn",
                   greatest(sum(debit_balance) - sum(credit_balance), 0) AS "Debit",
                   greatest(sum(credit_balance) - sum(debit_balance), 0) AS "Credit"
              FROM v_trial_balance
             WHERE @consolidated OR branch_id = @branchId
             GROUP BY code
            HAVING sum(debit_balance) <> sum(credit_balance)
             ORDER BY code
            """, new { consolidated, branchId = ctx.BranchId })).ToList();
        return new TrialBalance(DateTime.UtcNow, rows, rows.Sum(r => r.Debit), rows.Sum(r => r.Credit));
    }

    public static async Task<IReadOnlyList<VoucherDto>> DayBookAsync(NpgsqlConnection conn, RequestContext ctx, DateOnly date)
    {
        ctx.Require("report.view");
        var vouchers = (await conn.QueryAsync<VoucherHead>(
            """
            SELECT v.id AS "Id", v.voucher_no AS "VoucherNo", v.business_date AS "BusinessDate", v.voucher_type AS "VoucherType",
                   v.event_code AS "EventCode", v.narration AS "Narration", mk.full_name AS "MakerName",
                   ck.full_name AS "CheckerName", rv.voucher_no AS "ReversesVoucherNo"
              FROM voucher v
              JOIN app_user mk      ON mk.id = v.maker_id
              LEFT JOIN app_user ck ON ck.id = v.checker_id
              LEFT JOIN voucher rv  ON rv.id = v.reverses_voucher_id
             WHERE v.branch_id = @branchId AND v.business_date = @date
             ORDER BY v.id
            """, new { branchId = ctx.BranchId, date })).ToList();

        var ids = vouchers.Select(v => v.Id).ToArray();
        var lines = (await conn.QueryAsync<LineRow>(
            """
            SELECT vl.voucher_id AS "VoucherId", vl.gl_code AS "GlCode", g.name_en AS "GlNameEn", g.name_kn AS "GlNameKn",
                   s.account_no AS "AccountNo", vl.debit AS "Debit", vl.credit AS "Credit"
              FROM voucher_line vl
              JOIN gl_account g       ON g.code = vl.gl_code
              LEFT JOIN sub_account s ON s.id = vl.sub_account_id
             WHERE vl.voucher_id = ANY(@ids)
             ORDER BY vl.voucher_id, vl.line_no
            """, new { ids })).ToLookup(l => l.VoucherId);

        return vouchers.Select(v => new VoucherDto(v.Id, v.VoucherNo, v.BusinessDate, v.VoucherType, v.EventCode, v.Narration,
            v.MakerName, v.CheckerName, v.ReversesVoucherNo,
            lines[v.Id].Select(l => new VoucherLineDto(l.GlCode, l.GlNameEn, l.GlNameKn, l.AccountNo, l.Debit, l.Credit)).ToList())).ToList();
    }

    private sealed record VoucherHead(long Id, string VoucherNo, DateOnly BusinessDate, string VoucherType, string EventCode,
        string? Narration, string MakerName, string? CheckerName, string? ReversesVoucherNo);

    private sealed record LineRow(long VoucherId, string GlCode, string GlNameEn, string GlNameKn, string? AccountNo, decimal Debit, decimal Credit);
}

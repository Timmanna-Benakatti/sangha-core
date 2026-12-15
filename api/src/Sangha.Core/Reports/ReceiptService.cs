using Dapper;
using Npgsql;
using Sangha.Core.Common;
using Sangha.Core.Ledger;

namespace Sangha.Core.Reports;

// A printable receipt or payment voucher for one posted voucher, as the member sees it:
// the cash drawer line is left out; what remains is what was paid in or paid out, and for what.

public sealed record ReceiptSangha(string NameEn, string NameKn, string? RegistrationNo, string? AddressEn, string? AddressKn,
    string? Phone, string BranchNameEn, string BranchNameKn, string BranchCode = "");

public sealed record ReceiptMember(long Id, string MemberNo, string NameEn, string? NameKn, string? FatherOrSpouse, string? Phone);

public sealed record ReceiptLine(string? AccountNo, string? ProductKind, string NameEn, string NameKn, decimal Amount,
    string Side, decimal? BalanceAfter);

public sealed record Receipt(long VoucherId, string VoucherNo, string VoucherType, string EventCode, DateOnly BusinessDate,
    DateTime PostedAt, string? Narration, string MakerName, string? CheckerName, string Mode,
    string? ReversesVoucherNo, long? ReversesVoucherId, string? ReversedByVoucherNo, long? ReversedByVoucherId, string? ReversalReason,
    decimal Total, ReceiptSangha Sangha, ReceiptMember? Member, IReadOnlyList<ReceiptLine> Lines, int PrintCount);

public static class ReceiptService
{
    public static async Task<Receipt> GetAsync(NpgsqlConnection conn, RequestContext ctx, long voucherId)
    {
        if (!ctx.Can("member.view") && !ctx.Can("report.view")) throw DomainException.Forbidden();

        var v = await conn.QuerySingleOrDefaultAsync<Head>(
            """
            SELECT v.id, v.voucher_no, v.voucher_type, v.event_code, v.business_date, v.posted_at, v.narration,
                   coalesce(mk.full_name, mk.username) AS maker_name, ck.full_name AS checker_name,
                   rv.voucher_no AS reverses_no, rv.id AS reverses_id,
                   rb.voucher_no AS reversed_by_no, rb.id AS reversed_by_id, rb.narration AS reversal_reason,
                   b.name_en AS branch_en, b.name_kn AS branch_kn, b.code AS branch_code
              FROM voucher v
              JOIN branch b         ON b.id = v.branch_id
              JOIN app_user mk      ON mk.id = v.maker_id
              LEFT JOIN app_user ck ON ck.id = v.checker_id
              LEFT JOIN voucher rv  ON rv.id = v.reverses_voucher_id
              LEFT JOIN voucher rb  ON rb.reverses_voucher_id = v.id
             WHERE v.id = @voucherId
            """, new { voucherId }) ?? throw DomainException.NotFound("Voucher");

        var rows = (await conn.QueryAsync<LineRow>(
            """
            SELECT vl.line_no, vl.gl_code, coalesce(ac.name_en, g.name_en) AS gl_en, coalesce(ac.name_kn, g.name_kn) AS gl_kn, vl.debit, vl.credit,
                   s.account_no, s.owner_type, s.member_id, p.kind, p.name_en AS product_en, p.name_kn AS product_kn,
                   st.running_balance
              FROM voucher_line vl
              JOIN gl_account g       ON g.code = vl.gl_code
              LEFT JOIN sub_account s ON s.id = vl.sub_account_id
              LEFT JOIN product p     ON p.id = s.product_id
              LEFT JOIN v_account_statement st ON st.voucher_id = vl.voucher_id AND st.line_no = vl.line_no
              LEFT JOIN admission_charge ac ON ac.gl_code = vl.gl_code AND vl.sub_account_id IS NULL
             WHERE vl.voucher_id = @voucherId
             ORDER BY vl.line_no
            """, new { voucherId })).ToList();

        // The member's side of the voucher: everything except the cashier's drawer
        var cashSide = rows.Where(r => r.OwnerType == "TELLER").ToList();
        var lines = rows.Where(r => r.OwnerType != "TELLER").Select(r => new ReceiptLine(
            r.AccountNo, r.Kind, r.ProductEn ?? r.GlEn, r.ProductKn ?? r.GlKn,
            r.Credit > 0 ? r.Credit : r.Debit, r.Credit > 0 ? "CR" : "DR",
            r.MemberId is null ? null : r.RunningBalance)).ToList();
        var total = cashSide.Count > 0 ? cashSide.Sum(c => c.Debit + c.Credit) : lines.Where(l => l.Side == "CR").Sum(l => l.Amount);

        var memberId = rows.FirstOrDefault(r => r.MemberId is not null)?.MemberId;
        var member = memberId is null ? null : await conn.QuerySingleAsync<ReceiptMember>(
            """
            SELECT id AS "Id", member_no AS "MemberNo", name_en AS "NameEn", name_kn AS "NameKn",
                   father_or_spouse AS "FatherOrSpouse", phone AS "Phone"
              FROM member WHERE id = @memberId
            """, new { memberId });

        var sangha = await conn.QuerySingleAsync<(string NameEn, string NameKn, string? Reg, string? AddrEn, string? AddrKn, string? Phone)>(
            "SELECT name_en, name_kn, registration_no, address_en, address_kn, phone FROM sangha_profile");

        var printCount = await conn.ExecuteScalarAsync<int>(
            "SELECT count(*) FROM audit_log WHERE action = 'RECEIPT_PRINTED' AND entity = 'voucher' AND entity_id = @no", new { no = v.VoucherNo });

        return new Receipt(v.Id, v.VoucherNo, v.VoucherType, v.EventCode, v.BusinessDate, v.PostedAt, v.Narration, v.MakerName, v.CheckerName,
            cashSide.Count > 0 ? "CASH" : "TRANSFER",
            v.ReversesNo, v.ReversesId, v.ReversedByNo, v.ReversedById, v.ReversalReason, total,
            new ReceiptSangha(sangha.NameEn, sangha.NameKn, sangha.Reg, sangha.AddrEn, sangha.AddrKn, sangha.Phone, v.BranchEn, v.BranchKn, v.BranchCode),
            member, lines, printCount);
    }

    /// <summary>Records a print, so later prints are marked "Duplicate". Returns how many times it has now been printed.</summary>
    public static async Task<int> MarkPrintedAsync(NpgsqlConnection conn, RequestContext ctx, long voucherId, string copies)
    {
        if (!ctx.Can("member.view") && !ctx.Can("report.view")) throw DomainException.Forbidden();
        var no = await conn.ExecuteScalarAsync<string?>("SELECT voucher_no FROM voucher WHERE id = @voucherId", new { voucherId })
                 ?? throw DomainException.NotFound("Voucher");
        await Audit.WriteAsync(conn, null, ctx, "RECEIPT_PRINTED", "voucher", no, new { copies = copies is "OFFICE_AND_MEMBER" ? copies : "SINGLE" });
        return await conn.ExecuteScalarAsync<int>(
            "SELECT count(*) FROM audit_log WHERE action = 'RECEIPT_PRINTED' AND entity = 'voucher' AND entity_id = @no", new { no });
    }

    private sealed record Head(long Id, string VoucherNo, string VoucherType, string EventCode, DateOnly BusinessDate, DateTime PostedAt,
        string? Narration, string MakerName, string? CheckerName, string? ReversesNo, long? ReversesId,
        string? ReversedByNo, long? ReversedById, string? ReversalReason, string BranchEn, string BranchKn, string BranchCode);

    private sealed record LineRow(short LineNo, string GlCode, string GlEn, string GlKn, decimal Debit, decimal Credit,
        string? AccountNo, string? OwnerType, long? MemberId, string? Kind, string? ProductEn, string? ProductKn, decimal? RunningBalance);
}

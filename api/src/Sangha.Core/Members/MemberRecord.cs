using Dapper;
using Npgsql;
using Sangha.Core.Common;
using Sangha.Core.Ledger;

namespace Sangha.Core.Members;

// ---------- Passbook: one list of vouchers; the web shows it by transaction or as passbook columns ----------
public sealed record PassbookAccount(string AccountNo, string ProductCode, string ProductKind, string NameEn, string NameKn,
    decimal OpeningBalance, decimal ClosingBalance);

public sealed record PassbookLine(string AccountNo, string ProductKind, decimal Debit, decimal Credit, decimal Balance);

public sealed record PassbookEntry(long VoucherId, string VoucherNo, DateOnly BusinessDate, DateTime PostedAt,
    string EventCode, string VoucherType, string? Narration, string MakerName, bool Reversed, bool IsReversal,
    IReadOnlyList<PassbookLine> Lines);

public sealed record Passbook(DateOnly? From, DateOnly? To, IReadOnlyList<PassbookAccount> Accounts, IReadOnlyList<PassbookEntry> Entries);

// ---------- Activity log ----------
public sealed record ActivityItem(long Id, DateTime At, string Action, string? UserName, string? Role, string? Reference, string? Note, decimal? Amount,
    string? Section, IReadOnlyList<FieldChange>? Changes);
public sealed record NoteInput(string Text);

public static partial class MemberService
{
    private const int PassbookLimit = 500;

    public static async Task<Passbook> PassbookAsync(NpgsqlConnection conn, RequestContext ctx, long memberId, DateOnly? from, DateOnly? to)
    {
        ctx.Require("member.view");
        await EnsureMemberAsync(conn, memberId);
        if (from is { } f && to is { } t && f > t) throw new DomainException("VALIDATION", "from date is after to date");

        var lines = (await conn.QueryAsync<(long VoucherId, string VoucherNo, DateOnly BusinessDate, DateTime PostedAt, string EventCode,
            string VoucherType, string? Narration, string MakerName, bool Reversed, bool IsReversal, string AccountNo, string ProductKind,
            decimal Debit, decimal Credit, decimal Balance)>(
            """
            SELECT st.voucher_id, st.voucher_no, st.business_date, v.posted_at, st.event_code, v.voucher_type, st.narration,
                   coalesce(u.full_name, u.username) AS maker_name,
                   EXISTS (SELECT 1 FROM voucher r WHERE r.reverses_voucher_id = v.id) AS reversed,
                   v.reverses_voucher_id IS NOT NULL AS is_reversal,
                   st.account_no, p.kind, st.debit, st.credit, st.running_balance
              FROM v_account_statement st
              JOIN sub_account s ON s.id = st.sub_account_id
              JOIN product p     ON p.id = s.product_id
              JOIN voucher v     ON v.id = st.voucher_id
              JOIN app_user u    ON u.id = v.maker_id
             WHERE s.member_id = @memberId
               AND (@from::date IS NULL OR st.business_date >= @from::date)
               AND (@to::date IS NULL OR st.business_date <= @to::date)
             ORDER BY st.voucher_id, st.line_no
            """, new { memberId, from, to })).ToList();

        var entries = lines.GroupBy(l => l.VoucherId)
            .Select(g =>
            {
                var h = g.First();
                return new PassbookEntry(h.VoucherId, h.VoucherNo, h.BusinessDate, h.PostedAt, h.EventCode, h.VoucherType, h.Narration,
                    h.MakerName, h.Reversed, h.IsReversal,
                    g.Select(l => new PassbookLine(l.AccountNo, l.ProductKind, l.Debit, l.Credit, l.Balance)).ToList());
            })
            .TakeLast(PassbookLimit)
            .ToList();

        var accounts = (await conn.QueryAsync<PassbookAccount>(
            """
            SELECT s.account_no AS "AccountNo", p.code AS "ProductCode", p.kind AS "ProductKind",
                   p.name_en AS "NameEn", p.name_kn AS "NameKn",
                   coalesce((SELECT st.running_balance FROM v_account_statement st
                              WHERE st.sub_account_id = s.id AND @from::date IS NOT NULL AND st.business_date < @from::date
                              ORDER BY st.voucher_id DESC, st.line_no DESC LIMIT 1), 0) AS "OpeningBalance",
                   coalesce((SELECT st.running_balance FROM v_account_statement st
                              WHERE st.sub_account_id = s.id AND (@to::date IS NULL OR st.business_date <= @to::date)
                              ORDER BY st.voucher_id DESC, st.line_no DESC LIMIT 1), 0) AS "ClosingBalance"
              FROM sub_account s JOIN product p ON p.id = s.product_id
             WHERE s.member_id = @memberId
             ORDER BY CASE p.kind WHEN 'SHARE' THEN 1 WHEN 'SAVINGS' THEN 2 WHEN 'PIGMY' THEN 3 WHEN 'RECURRING' THEN 4
                                  WHEN 'FIXED' THEN 5 ELSE 6 END, s.account_no
            """, new { memberId, from, to })).ToList();

        return new Passbook(from, to, accounts, entries);
    }

    /// <summary>Everything that happened to the member and their accounts, newest first, including staff notes.</summary>
    public static async Task<IReadOnlyList<ActivityItem>> ActivityAsync(NpgsqlConnection conn, RequestContext ctx, long memberId, int limit = 100)
    {
        ctx.Require("member.view");
        await EnsureMemberAsync(conn, memberId);
        var rows = await conn.QueryAsync<ActivityRow>(
            """
            WITH accts AS (SELECT account_no FROM sub_account WHERE member_id = @memberId),
                 vouchers AS (SELECT DISTINCT v.voucher_no FROM voucher v
                                JOIN voucher_line vl ON vl.voucher_id = v.id
                                JOIN sub_account s ON s.id = vl.sub_account_id
                               WHERE s.member_id = @memberId)
            SELECT a.id AS "Id", a.at AS "At", a.action AS "Action",
                   coalesce(u.full_name, u.username) AS "UserName",
                   (SELECT r.role_code FROM user_branch_role r WHERE r.user_id = a.user_id AND r.branch_id = a.branch_id LIMIT 1) AS "Role",
                   coalesce(a.details->>'AccountNo', CASE WHEN a.entity = 'voucher' THEN a.entity_id END) AS "Reference",
                   a.details->>'text' AS "Note",
                   (a.details->>'Amount')::numeric AS "Amount",
                   a.details->>'section' AS "Section", a.details->'changes' AS "ChangesJson"
              FROM audit_log a
              LEFT JOIN app_user u ON u.id = a.user_id
             WHERE (a.entity = 'member' AND a.entity_id = @memberIdText)
                OR (a.entity = 'voucher' AND a.entity_id IN (SELECT voucher_no FROM vouchers))
                OR (a.details->>'VoucherNo' IN (SELECT voucher_no FROM vouchers))
                OR (a.details->>'AccountNo' IN (SELECT account_no FROM accts))
             ORDER BY a.at DESC, a.id DESC
             LIMIT @limit
            """, new { memberId, memberIdText = memberId.ToString(), limit });
        return rows.Select(r => new ActivityItem(r.Id, r.At, r.Action, r.UserName, r.Role, r.Reference, r.Note, r.Amount, r.Section,
            r.ChangesJson is null ? null : System.Text.Json.JsonSerializer.Deserialize<List<FieldChange>>(r.ChangesJson, ChangeJson))).ToList();
    }

    private static readonly System.Text.Json.JsonSerializerOptions ChangeJson = new(System.Text.Json.JsonSerializerDefaults.Web);

    private sealed record ActivityRow(long Id, DateTime At, string Action, string? UserName, string? Role, string? Reference, string? Note,
        decimal? Amount, string? Section, string? ChangesJson);

    public static async Task<ActivityItem> AddNoteAsync(NpgsqlConnection conn, RequestContext ctx, long memberId, NoteInput note)
    {
        ctx.Require("member.view");
        await EnsureMemberAsync(conn, memberId);
        var text = Clean(note.Text);
        if (text is null) throw new DomainException("VALIDATION", "note is empty");
        if (text.Length > 500) throw new DomainException("VALIDATION", "note must be 500 characters or fewer");
        await Audit.WriteAsync(conn, null, ctx, "MEMBER_NOTE", "member", memberId.ToString(), new { text });
        return (await ActivityAsync(conn, ctx, memberId, 1))[0];
    }

    /// <summary>Other members with this member's mobile number. Usually family; sometimes a data-entry mistake.</summary>
    public static async Task<IReadOnlyList<DuplicateMatch>> SameMobileAsync(NpgsqlConnection conn, RequestContext ctx, long memberId)
    {
        ctx.Require("member.view");
        return (await conn.QueryAsync<DuplicateMatch>(
            """
            SELECT o.id AS "Id", o.member_no AS "MemberNo", o.name_en AS "NameEn", o.phone AS "Phone",
                   o.date_of_birth AS "DateOfBirth", 'PHONE' AS "Reason"
              FROM member m JOIN member o ON o.phone = m.phone AND o.id <> m.id
             WHERE m.id = @memberId AND m.phone IS NOT NULL
             ORDER BY o.id
            """, new { memberId })).ToList();
    }

    /// <summary>Adds or replaces one picture (photo, signature, Aadhaar...). The old one is replaced.</summary>
    public static async Task SaveDocumentAsync(NpgsqlConnection conn, RequestContext ctx, long memberId, DocumentInput input)
    {
        ctx.Require("member.edit");
        await EnsureMemberAsync(conn, memberId);
        var errors = new List<string>();
        var doc = ParseDocument(input, errors);
        if (doc is null) throw new DomainException("VALIDATION", string.Join("; ", errors));
        await using var tx = await conn.BeginTransactionAsync();
        var replaced = await conn.ExecuteScalarAsync<bool>(
            "SELECT EXISTS (SELECT 1 FROM member_document WHERE member_id = @memberId AND kind = @Kind)", new { memberId, doc.Kind }, tx);
        await conn.ExecuteAsync(
            """
            INSERT INTO member_document (member_id, kind, content_type, content, uploaded_by)
            VALUES (@memberId, @Kind, @ContentType, @Content, @userId)
            ON CONFLICT (member_id, kind) DO UPDATE
               SET content_type = EXCLUDED.content_type, content = EXCLUDED.content,
                   uploaded_by = EXCLUDED.uploaded_by, uploaded_at = now()
            """, new { memberId, doc.Kind, doc.ContentType, doc.Content, userId = ctx.UserId }, tx);
        await Audit.WriteAsync(conn, tx, ctx, replaced ? "DOCUMENT_REPLACED" : "DOCUMENT_ADDED", "member", memberId.ToString(), new { kind = doc.Kind });
        await tx.CommitAsync();
    }

    private static async Task EnsureMemberAsync(NpgsqlConnection conn, long memberId)
    {
        if (!await conn.ExecuteScalarAsync<bool>("SELECT EXISTS (SELECT 1 FROM member WHERE id = @memberId)", new { memberId }))
            throw new DomainException("MEMBER_NOT_FOUND", "Member not found", 404);
    }
}

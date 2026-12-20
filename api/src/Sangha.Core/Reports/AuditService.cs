using System.Text;
using Dapper;
using Npgsql;
using Sangha.Core.Common;
using Sangha.Core.Ledger;

namespace Sangha.Core.Reports;

/// <summary>
/// Filters for the logs. Empty means any. Log picks which of the two logs: ACTIVITY (money, members, approvals,
/// the day, settings, printing) or ACCESS (sign-ins, failed attempts, passwords, staff accounts).
/// </summary>
public sealed record AuditFilter(DateOnly? From, DateOnly? To, string? Category, long? UserId, long? MemberId, string? Q, bool AllBranches,
    string? Log = null);

/// <summary>A staff account as the login log shows it: when they last signed in and how their password stands.</summary>
public sealed record StaffAccount(long Id, string Name, string Username, string Status, int FailedLogins, DateTime? LastLoginAt,
    DateTime? PasswordChangedAt, bool MustChangePassword, string? Roles);

public sealed record AuditEntry(long Id, DateTime At, string Action, string Category, long? UserId, string? UserName, string? Role,
    string? BranchNameEn, string? BranchNameKn, long? MemberId, string? MemberNo, string? MemberName,
    long? VoucherId, string? VoucherNo, decimal? Amount, string? Details, string? ClientIp, string? Device);

public sealed record AuditPage(IReadOnlyList<AuditEntry> Items, int Total, IReadOnlyDictionary<string, int> CategoryCounts);
public sealed record AuditCheck(long Checked, long? FirstBrokenId);
public sealed record StaffOption(long Id, string Name);

public static class AuditService
{
    /// <summary>Categories of the transactions log.</summary>
    public static readonly string[] ActivityCategories = ["MONEY", "MEMBER", "APPROVAL", "DAY", "SETTINGS", "PRINT", "OTHER"];
    /// <summary>Categories of the login and security log.</summary>
    public static readonly string[] AccessCategories = ["SIGNIN", "FAILED", "PASSWORD", "USERS"];

    public static bool IsAccessLog(AuditFilter f) => string.Equals(f.Log, "ACCESS", StringComparison.OrdinalIgnoreCase);
    private static string[] CategoriesOf(AuditFilter f) => IsAccessLog(f) ? AccessCategories : ActivityCategories;

    // Everything is derived in one CTE so filters, counts and the page all agree
    private const string Base =
        """
        WITH e AS (
          SELECT a.*,
                 CASE
                   WHEN a.action IN ('BANK_PAYMENT_SENT','BANK_PAYMENT_REVERSED','BANK_CREDIT','BANK_CREDIT_UNMATCHED','BANK_CREDIT_PLACED','BANK_CREDIT_RETURNED','BANK_STATEMENT_POSTED','SAVINGS_OPENED','CHEQUE_RECEIVED','CHEQUE_DEPOSITED','CHEQUE_CLEARED','CHEQUE_BOUNCED','CHEQUE_RETURNED','SB_DEPOSIT_CASH','SB_WITHDRAWAL_CASH','VOUCHER_REVERSED','MEMBER_CLOSED','VOUCHER_POSTED','OPENING_POSTED','FD_OPENED','FD_CLOSED','FD_RENEWED','FD_INTEREST_PAID','GOLD_LOAN_APPLIED','GOLD_LOAN_SANCTIONED','GOLD_LOAN_PAYMENT','GOLD_LOAN_CLOSED','GOLD_PHOTO_ADDED','SB_INTEREST_POSTED','SB_INTEREST_REVERSED','RD_OPENED','RD_INSTALMENT','RD_CLOSED','RD_ALLOWED','DL_SANCTIONED','DL_PAYMENT','DL_CLOSED','LOAN_APPLIED','LOAN_SANCTIONED','LOAN_PAYMENT','LOAN_CLOSED','PIGMY_OPENED','PIGMY_SHEET','PIGMY_CLOSED','PIGMY_HANDOVER','PIGMY_COMMISSION_BOOKED','PIGMY_COMMISSION_PAID') THEN 'MONEY'
                   WHEN a.action IN ('MEMBER_ADMITTED','MEMBER_UPDATED','MEMBER_NOTE','DOCUMENT_ADDED','DOCUMENT_REPLACED','CLOSURE_REQUESTED') THEN 'MEMBER'
                   WHEN a.action LIKE 'APPROVAL_%' THEN 'APPROVAL'
                   WHEN a.action IN ('DAY_OPEN','DAY_CLOSE','CASH_COUNTED','CASH_HANDOVER_ACCEPTED','CASH_RECOUNT_ASKED','CASH_ISSUED') THEN 'DAY'
                   WHEN a.action IN ('LOGIN','LOGOUT') THEN 'SIGNIN'
                   WHEN a.action IN ('LOGIN_FAILED','ACCOUNT_LOCKED') THEN 'FAILED'
                   WHEN a.action IN ('PASSWORD_CHANGED','PASSWORD_RESET') THEN 'PASSWORD'
                   WHEN a.action LIKE 'USER_%' OR a.action = 'DRAWER_OPENED' THEN 'USERS'
                   WHEN a.action IN ('SETTING_CHANGED','GOLD_RATE_SET','MEMBERS_EXPORTED','AUDIT_EXPORTED','HEAD_ADDED','HEAD_UPDATED','BRANCH_ADDED','OPENING_SAVED','MEMBERS_IMPORTED','MEMBERS_IMPORT_CLEARED','BACKUP_TAKEN','BACKUP_DOWNLOADED','PIGMY_SCHEME_ADDED','PIGMY_SCHEME_CHANGED','PIGMY_AGENT_ADDED','PIGMY_AGENT_CHANGED','PIGMY_ACCOUNTS_MOVED','SMS_SETTINGS_CHANGED','SMS_TEMPLATE_CHANGED','SMS_TEST','SMS_RETRIED') THEN 'SETTINGS'
                   WHEN a.action = 'RECEIPT_PRINTED' THEN 'PRINT'
                   ELSE 'OTHER' END AS category,
                 v.id AS voucher_id, v.voucher_no AS v_no,
                 coalesce(
                   CASE WHEN a.entity = 'member' AND a.entity_id ~ '^[0-9]+$' THEN a.entity_id::bigint END,
                   (SELECT s.member_id FROM voucher_line vl JOIN sub_account s ON s.id = vl.sub_account_id
                     WHERE vl.voucher_id = v.id AND s.member_id IS NOT NULL LIMIT 1),
                   (SELECT s.member_id FROM sub_account s WHERE s.account_no = a.details->>'AccountNo'),
                   (SELECT coalesce((r.payload->>'memberId')::bigint, s.member_id)
                      FROM txn_request r LEFT JOIN sub_account s ON s.account_no = r.payload->>'accountNo'
                     WHERE a.entity = 'txn_request' AND a.entity_id ~ '^[0-9]+$' AND r.id = a.entity_id::bigint)
                 ) AS member_id
            FROM audit_log a
            LEFT JOIN voucher v ON v.voucher_no = coalesce(CASE WHEN a.entity = 'voucher' THEN a.entity_id END, a.details->>'VoucherNo')
           WHERE a.at >= @fromTs AND a.at < @toTs
             AND (@allBranches OR a.branch_id = @branchId OR a.branch_id IS NULL)
             AND (@userId::bigint IS NULL OR a.user_id = @userId::bigint)
        )
        """;

    private const string Where =
        """
         WHERE e.category = ANY(@logCategories)
           AND (@memberId::bigint IS NULL OR e.member_id = @memberId::bigint)
           AND (@q = '' OR m.name_en ILIKE @contains OR m.member_no ILIKE @prefix OR e.v_no ILIKE @contains
                OR u.full_name ILIKE @contains OR e.details::text ILIKE @contains)
        """;

    private const string Joins =
        """
          FROM e
          LEFT JOIN member m   ON m.id = e.member_id
          LEFT JOIN app_user u ON u.id = e.user_id
          LEFT JOIN branch b   ON b.id = e.branch_id
        """;

    public static async Task<AuditPage> ListAsync(NpgsqlConnection conn, RequestContext ctx, AuditFilter f, int page, int pageSize)
    {
        ctx.Require("audit.view");
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 200);
        var args = Args(ctx, f, (page - 1) * pageSize, pageSize);

        var counts = (await conn.QueryAsync<(string Category, int Count)>(
            Base + "SELECT e.category, count(*)::int" + Joins + Where + " GROUP BY e.category", args)).ToDictionary(c => c.Category, c => c.Count);
        foreach (var c in CategoriesOf(f)) counts.TryAdd(c, 0);

        var catWhere = " AND (@category::text IS NULL OR e.category = @category::text)";
        var total = await conn.ExecuteScalarAsync<int>(Base + "SELECT count(*)::int" + Joins + Where + catWhere, args);
        var items = (await conn.QueryAsync<AuditEntry>(Base + Select + Joins + Where + catWhere +
            " ORDER BY e.id DESC OFFSET @offset LIMIT @pageSize", args)).ToList();
        return new AuditPage(items, total, counts);
    }

    private const string Select =
        """
        SELECT e.id AS "Id", e.at AS "At", e.action AS "Action", e.category AS "Category", e.user_id AS "UserId",
               coalesce(u.full_name, u.username) AS "UserName",
               (SELECT r.role_code FROM user_branch_role r WHERE r.user_id = e.user_id
                 ORDER BY (r.branch_id = e.branch_id) DESC NULLS LAST LIMIT 1) AS "Role",
               b.name_en AS "BranchNameEn", b.name_kn AS "BranchNameKn",
               e.member_id AS "MemberId", m.member_no AS "MemberNo", m.name_en AS "MemberName",
               e.voucher_id AS "VoucherId", e.v_no AS "VoucherNo",
               coalesce((e.details->>'Amount')::numeric, (e.details->>'amount')::numeric,
                        (SELECT nullif(sum(vl.debit), 0) FROM voucher_line vl WHERE vl.voucher_id = e.voucher_id AND vl.gl_code = '3102'),
                        (SELECT nullif(sum(vl.credit), 0) FROM voucher_line vl WHERE vl.voucher_id = e.voucher_id AND vl.gl_code = '3102'),
                        (SELECT nullif(sum(vl.debit), 0) FROM voucher_line vl WHERE vl.voucher_id = e.voucher_id)) AS "Amount",
               e.details::text AS "Details", e.client_ip AS "ClientIp", e.user_agent AS "Device"
        """;

    public static async Task<AuditCheck> VerifyAsync(NpgsqlConnection conn, RequestContext ctx)
    {
        ctx.Require("audit.view");
        var r = await conn.QuerySingleAsync<(long Checked, long? FirstBroken)>("SELECT checked, first_broken_id FROM verify_audit_chain()");
        return new AuditCheck(r.Checked, r.FirstBroken);
    }

    /// <summary>Every staff account with its last sign-in, failed attempts and password state, for the login log.</summary>
    public static async Task<IReadOnlyList<StaffAccount>> AccountsAsync(NpgsqlConnection conn, RequestContext ctx)
    {
        ctx.Require("audit.view");
        return (await conn.QueryAsync<StaffAccount>(
            """
            SELECT u.id AS "Id", coalesce(u.full_name, u.username) AS "Name", u.username AS "Username", u.status AS "Status",
                   u.failed_logins::int AS "FailedLogins", u.last_login_at AS "LastLoginAt", u.password_changed_at AS "PasswordChangedAt",
                   u.must_change_password AS "MustChangePassword",
                   (SELECT string_agg(DISTINCT r.role_code, ',') FROM user_branch_role r WHERE r.user_id = u.id) AS "Roles"
              FROM app_user u
             ORDER BY (u.status = 'LOCKED') DESC, u.failed_logins DESC, u.last_login_at DESC NULLS LAST, 2
            """)).ToList();
    }

    public static async Task<IReadOnlyList<StaffOption>> StaffAsync(NpgsqlConnection conn, RequestContext ctx)
    {
        ctx.Require("audit.view");
        return (await conn.QueryAsync<StaffOption>(
            "SELECT id AS \"Id\", coalesce(full_name, username) AS \"Name\" FROM app_user ORDER BY 2")).ToList();
    }

    /// <summary>The filtered log as CSV for the auditor (up to 50,000 rows). Exporting is itself logged.</summary>
    public static async Task<byte[]> ExportCsvAsync(NpgsqlConnection conn, RequestContext ctx, AuditFilter f)
    {
        ctx.Require("audit.view");
        var args = Args(ctx, f, 0, 50_000);
        var rows = (await conn.QueryAsync<AuditEntry>(Base + Select + Joins + Where +
            " AND (@category::text IS NULL OR e.category = @category::text) ORDER BY e.id OFFSET @offset LIMIT @pageSize", args)).ToList();
        var sb = new StringBuilder("Entry,Date time,Category,Action,Staff,Role,Branch,Member no,Member,Voucher,Amount,Details,IP,Device\n");
        foreach (var r in rows)
            sb.AppendLine(string.Join(',', new[] { r.Id.ToString(), r.At.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss"), r.Category, r.Action,
                r.UserName, r.Role, r.BranchNameEn, r.MemberNo, r.MemberName, r.VoucherNo, r.Amount?.ToString("0.00"), r.Details, r.ClientIp, r.Device }.Select(Csv)));
        await Audit.WriteAsync(conn, null, ctx, "AUDIT_EXPORTED", null, null, new { rows = rows.Count, log = IsAccessLog(f) ? "ACCESS" : "ACTIVITY", filter = f });
        return [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(sb.ToString())];
    }

    private static object Args(RequestContext ctx, AuditFilter f, int offset, int pageSize)
    {
        if (f.AllBranches && !(ctx.Can("report.consolidated") || ctx.Role is "ADMIN" or "MANAGER" or "AUDITOR"))
            throw DomainException.Forbidden("Only managers and auditors can see all branches together");
        var to = f.To ?? DateOnly.FromDateTime(DateTime.Now);
        var from = f.From ?? to.AddDays(-6);
        if (from > to) throw new DomainException("VALIDATION", "from date is after to date");
        if (f.MemberId is null && to.DayNumber - from.DayNumber > 366) throw new DomainException("VALIDATION", "choose at most one year at a time");
        var category = f.Category?.Trim().ToUpperInvariant() is { Length: > 0 } c && c != "ALL" ? c : null;
        if (category is not null && !CategoriesOf(f).Contains(category)) throw new DomainException("VALIDATION", "unknown category");
        var q = (f.Q ?? "").Trim();
        // Dates are the sangha's local days (India), stored as UTC instants
        var ist = TimeSpan.FromHours(5.5);
        return new
        {
            fromTs = new DateTimeOffset(from.ToDateTime(TimeOnly.MinValue), ist).UtcDateTime,
            toTs = new DateTimeOffset(to.AddDays(1).ToDateTime(TimeOnly.MinValue), ist).UtcDateTime,
            allBranches = f.AllBranches, branchId = ctx.BranchId, userId = f.UserId, memberId = f.MemberId, category, logCategories = CategoriesOf(f),
            q, contains = "%" + q + "%", prefix = q + "%", offset, pageSize
        };
    }

    private static string Csv(string? v)
    {
        v ??= "";
        if (v.Length > 0 && "=+-@\t\r".Contains(v[0])) v = "'" + v;
        return v.IndexOfAny([',', '"', '\n', '\r']) >= 0 ? "\"" + v.Replace("\"", "\"\"") + "\"" : v;
    }
}

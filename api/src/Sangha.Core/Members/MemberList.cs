using System.Text;
using Dapper;
using Npgsql;
using Sangha.Core.Common;
using Sangha.Core.Ledger;

namespace Sangha.Core.Members;

/// <summary>Filters for the member list. Empty values mean "any".</summary>
public sealed record MemberFilter(string? Q, string? Status, short? BranchId, DateOnly? JoinedFrom, DateOnly? JoinedTo, long? AddedBy);

public sealed record MemberListItem(long Id, string MemberNo, string NameEn, string? NameKn, string? FatherOrSpouse, string? Phone,
    string Status, DateOnly JoinedOn, string BranchCode, string BranchNameEn, string BranchNameKn, string? AddedBy, bool HasPhoto,
    string? Village);

public sealed record MemberListResult(IReadOnlyList<MemberListItem> Items, int Total, IReadOnlyDictionary<string, int> StatusCounts);

public sealed record FilterOption(long Id, string NameEn, string NameKn);
public sealed record MemberFilterOptions(IReadOnlyList<FilterOption> Branches, IReadOnlyList<FilterOption> Staff);

public static partial class MemberService
{
    private static readonly string[] Statuses = ["ACTIVE", "CLOSED", "DECEASED"];
    private const int ExportLimit = 20_000;

    // Status is applied separately so the tabs can show counts for every status under the other filters
    private const string ListWhere =
        """
         WHERE (@term = ''
            OR m.member_no ILIKE @prefix
            OR m.name_en ILIKE @contains
            OR m.name_kn ILIKE @contains
            OR m.father_or_spouse ILIKE @contains
            OR m.phone = @term
            OR (@term ~ '^[0-9]{3,}$' AND m.phone LIKE @contains)
            OR (@term ~ '^[0-9]+$' AND m.member_no ~ ('-0*' || ltrim(@term, '0') || '$'))
            OR m.old_account_no = @term
            OR m.aadhaar_last4 = @term
            OR m.pan = upper(@term)
            OR EXISTS (SELECT 1 FROM sub_account s WHERE s.member_id = m.id AND s.account_no ILIKE @prefix))
           AND (@branchId::smallint IS NULL OR m.home_branch_id = @branchId::smallint)
           AND (@joinedFrom::date IS NULL OR m.joined_on >= @joinedFrom::date)
           AND (@joinedTo::date IS NULL OR m.joined_on <= @joinedTo::date)
           AND (@addedBy::bigint IS NULL OR m.created_by = @addedBy::bigint)
        """;

    private const string ListSelect =
        """
        SELECT m.id AS "Id", m.member_no AS "MemberNo", m.name_en AS "NameEn", m.name_kn AS "NameKn",
               m.father_or_spouse AS "FatherOrSpouse", m.phone AS "Phone", m.status AS "Status", m.joined_on AS "JoinedOn",
               b.code AS "BranchCode", b.name_en AS "BranchNameEn", b.name_kn AS "BranchNameKn",
               coalesce(u.full_name, u.username) AS "AddedBy",
               EXISTS (SELECT 1 FROM member_document d WHERE d.member_id = m.id AND d.kind = 'PHOTO') AS "HasPhoto",
               (SELECT a.village_city FROM member_address a WHERE a.member_id = m.id AND a.kind = 'CURRENT') AS "Village"
          FROM member m
          JOIN branch b ON b.id = m.home_branch_id
          LEFT JOIN app_user u ON u.id = m.created_by
        """;

    public static async Task<MemberListResult> ListAsync(NpgsqlConnection conn, RequestContext ctx, MemberFilter f, int page, int pageSize)
    {
        ctx.Require("member.view");
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 100);
        var args = Args(f, (page - 1) * pageSize, pageSize);

        var counts = (await conn.QueryAsync<(string Status, int Count)>(
            "SELECT m.status, count(*)::int FROM member m" + ListWhere + " GROUP BY m.status", args))
            .ToDictionary(c => c.Status, c => c.Count);
        foreach (var s in Statuses) counts.TryAdd(s, 0);

        var statusWhere = " AND (@status::text IS NULL OR m.status = @status::text)";
        var total = await conn.ExecuteScalarAsync<int>("SELECT count(*) FROM member m" + ListWhere + statusWhere, args);
        var items = (await conn.QueryAsync<MemberListItem>(
            ListSelect + ListWhere + statusWhere + " ORDER BY m.id DESC OFFSET @offset LIMIT @pageSize", args)).ToList();
        return new MemberListResult(items, total, counts);
    }

    /// <summary>The filtered list as CSV (opens in Excel; Kannada names survive thanks to the byte-order mark). Logged.</summary>
    public static async Task<byte[]> ExportCsvAsync(NpgsqlConnection conn, RequestContext ctx, MemberFilter f)
    {
        ctx.Require("member.export");
        var args = Args(f, 0, ExportLimit);
        var rows = (await conn.QueryAsync<MemberListItem>(
            ListSelect + ListWhere + " AND (@status::text IS NULL OR m.status = @status::text) ORDER BY m.id OFFSET @offset LIMIT @pageSize", args)).ToList();

        var sb = new StringBuilder();
        sb.AppendLine("Member no,Name,Name (Kannada),Father or spouse,Mobile,Village,Joined,Branch,Added by,Status");
        foreach (var r in rows)
            sb.AppendLine(string.Join(',', new[] { r.MemberNo, r.NameEn, r.NameKn, r.FatherOrSpouse, r.Phone, r.Village,
                r.JoinedOn.ToString("dd-MM-yyyy"), r.BranchNameEn, r.AddedBy, r.Status }.Select(Csv)));

        await Audit.WriteAsync(conn, null, ctx, "MEMBERS_EXPORTED", "member", null, new { rows = rows.Count, filter = f });
        return [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(sb.ToString())];
    }

    public static async Task<MemberFilterOptions> FilterOptionsAsync(NpgsqlConnection conn, RequestContext ctx)
    {
        ctx.Require("member.view");
        var branches = (await conn.QueryAsync<FilterOption>(
            "SELECT id::bigint AS \"Id\", name_en AS \"NameEn\", name_kn AS \"NameKn\" FROM branch ORDER BY is_head_office DESC, name_en")).ToList();
        var staff = (await conn.QueryAsync<FilterOption>(
            """
            SELECT DISTINCT u.id AS "Id", coalesce(u.full_name, u.username) AS "NameEn", coalesce(u.full_name, u.username) AS "NameKn"
              FROM member m JOIN app_user u ON u.id = m.created_by ORDER BY 2
            """)).ToList();
        return new MemberFilterOptions(branches, staff);
    }

    private static object Args(MemberFilter f, int offset, int pageSize)
    {
        var term = (f.Q ?? "").Trim();
        var status = f.Status?.Trim().ToUpperInvariant() is { Length: > 0 } s && s != "ALL" ? s : null;
        if (status is not null && !Statuses.Contains(status)) throw new DomainException("VALIDATION", "unknown status");
        if (f.JoinedFrom is { } a && f.JoinedTo is { } b && a > b) throw new DomainException("VALIDATION", "from date is after to date");
        return new
        {
            term, prefix = term + "%", contains = "%" + term + "%", status, branchId = f.BranchId,
            joinedFrom = f.JoinedFrom, joinedTo = f.JoinedTo, addedBy = f.AddedBy, offset, pageSize
        };
    }

    /// <summary>Quotes a CSV cell, and defuses cells that Excel would run as a formula.</summary>
    private static string Csv(string? v)
    {
        v ??= "";
        if (v.Length > 0 && "=+-@\t\r".Contains(v[0])) v = "'" + v;
        return v.IndexOfAny([',', '"', '\n', '\r']) >= 0 ? "\"" + v.Replace("\"", "\"\"") + "\"" : v;
    }
}

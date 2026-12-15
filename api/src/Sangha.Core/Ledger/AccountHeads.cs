using Dapper;
using Npgsql;
using Sangha.Core.Common;
using Sangha.Core.Data;

namespace Sangha.Core.Ledger;

public sealed record HeadDto(string Code, string? ParentCode, int Level, string AccountType, string NormalBalance,
    bool IsControl, bool AllowManual, bool IsSystem, bool IsActive, string NameEn, string NameKn,
    decimal Debit, decimal Credit, decimal Balance, bool CanAddUnder);

public sealed record LedgerLineDto(long VoucherId, string VoucherNo, DateOnly BusinessDate, string EventCode, string? Narration,
    string? Party, string? AccountNo, string? OwnerName, decimal Debit, decimal Credit, decimal Balance, bool IsReversal, bool IsReversed);

public sealed record LedgerDto(string Code, string NameEn, string NameKn, string NormalBalance, bool IsControl, DateOnly From, DateOnly To,
    decimal Opening, decimal TotalDebit, decimal TotalCredit, decimal Closing, IReadOnlyList<LedgerLineDto> Lines, bool Truncated);

public sealed record NewHead(string ParentCode, string NameEn, string? NameKn);
public sealed record HeadUpdate(string NameEn, string? NameKn, bool IsActive);

public sealed record VoucherViewLine(string GlCode, string GlNameEn, string GlNameKn, string? AccountNo, string? OwnerName,
    decimal Debit, decimal Credit, string? Note);
public sealed record VoucherView(long Id, string VoucherNo, DateOnly BusinessDate, string VoucherType, string EventCode, string? Narration,
    string BranchCode, string BranchNameEn, string BranchNameKn, string MakerName, string? CheckerName, DateTime CreatedAt,
    string? Kind, string? Party, string? ReferenceNo, string? PaymentMode, string? InstrumentNo,
    long? ReversesId, string? ReversesNo, long? ReversedById, string? ReversedByNo, decimal Total, IReadOnlyList<VoucherViewLine> Lines);

/// <summary>The chart of accounts with balances, one head's ledger, and heads the sangha adds itself.</summary>
public static class AccountHeads
{
    /// <summary>Groups that take new heads. Cash is kept in drawers and the safe; member money only by its modules.</summary>
    private const string OpenGroupsSql =
        """
        p.level = 2 AND p.is_active AND p.code <> '3100'
        AND EXISTS (SELECT 1 FROM gl_account c WHERE c.parent_code = p.code AND c.allow_manual)
        """;

    public static async Task<IReadOnlyList<HeadDto>> ListAsync(NpgsqlConnection conn, RequestContext ctx, bool allBranches)
    {
        ctx.Require("report.view");
        EnsureAllBranches(ctx, allBranches);
        var rows = (await conn.QueryAsync<HeadRow>(
            $"""
            SELECT g.code AS "Code", g.parent_code AS "ParentCode", g.level::int AS "Level", g.account_type AS "AccountType",
                   g.normal_balance AS "NormalBalance", g.is_control AS "IsControl", g.allow_manual AS "AllowManual",
                   g.is_system AS "IsSystem", g.is_active AS "IsActive", g.name_en AS "NameEn", g.name_kn AS "NameKn",
                   coalesce(t.dr, 0) AS "Debit", coalesce(t.cr, 0) AS "Credit",
                   EXISTS (SELECT 1 FROM gl_account p WHERE p.code = g.code AND {OpenGroupsSql}) AS "CanAddUnder"
              FROM gl_account g
              LEFT JOIN (SELECT vl.gl_code, sum(vl.debit) AS dr, sum(vl.credit) AS cr
                           FROM voucher_line vl JOIN voucher v ON v.id = vl.voucher_id
                          WHERE @all OR v.branch_id = @b GROUP BY vl.gl_code) t ON t.gl_code = g.code
             ORDER BY g.code
            """, new { all = allBranches, b = ctx.BranchId })).ToList();

        // Roll ledgers up into their groups and classes
        var totals = rows.ToDictionary(r => r.Code, r => (r.Debit, r.Credit));
        foreach (var level in new[] { 3, 2 })
            foreach (var r in rows.Where(r => r.Level == level && r.ParentCode is not null))
            {
                var (pd, pc) = totals[r.ParentCode!];
                var (d, c) = totals[r.Code];
                totals[r.ParentCode!] = (pd + d, pc + c);
            }
        return rows.Select(r =>
        {
            var (d, c) = totals[r.Code];
            return new HeadDto(r.Code, r.ParentCode, r.Level, r.AccountType, r.NormalBalance, r.IsControl, r.AllowManual, r.IsSystem,
                r.IsActive, r.NameEn, r.NameKn, d, c, r.NormalBalance == "D" ? d - c : c - d, r.CanAddUnder);
        }).ToList();
    }

    public static async Task<LedgerDto> LedgerAsync(NpgsqlConnection conn, RequestContext ctx, string code, DateOnly? from, DateOnly? to,
        bool allBranches)
    {
        ctx.Require("report.view");
        EnsureAllBranches(ctx, allBranches);
        var head = await conn.QuerySingleOrDefaultAsync<(string Code, string NameEn, string NameKn, string Normal, bool IsControl, int Level)>(
            "SELECT code, name_en, name_kn, normal_balance, is_control, level::int FROM gl_account WHERE code = @code", new { code });
        if (head.Code is null) throw DomainException.NotFound("Account head");
        if (head.Level != 3) throw new DomainException("VALIDATION", "open a ledger, not a group; groups show their ledgers");

        var today = await conn.QuerySingleOrDefaultAsync<DateOnly?>(
            "SELECT max(business_date) FROM business_day WHERE branch_id = @b", new { b = ctx.BranchId }) ?? DateOnly.FromDateTime(DateTime.Today);
        var end = to ?? today;
        var start = from ?? new DateOnly(end.Month >= 4 ? end.Year : end.Year - 1, 4, 1);
        if (start > end) throw new DomainException("VALIDATION", "the from date is after the to date");
        if (end.DayNumber - start.DayNumber > 3 * 366) throw new DomainException("VALIDATION", "choose at most three years");

        var sign = head.Normal == "D" ? 1 : -1;
        var args = new { code, all = allBranches, b = ctx.BranchId, start, end };
        var opening = sign * await conn.ExecuteScalarAsync<decimal>(
            """
            SELECT coalesce(sum(vl.debit - vl.credit), 0) FROM voucher_line vl JOIN voucher v ON v.id = vl.voucher_id
             WHERE vl.gl_code = @code AND (@all OR v.branch_id = @b) AND v.business_date < @start
            """, args);
        const int max = 5000;
        var raw = (await conn.QueryAsync<RawLine>(
            """
            SELECT v.id AS "VoucherId", v.voucher_no AS "VoucherNo", v.business_date AS "BusinessDate", v.event_code AS "EventCode",
                   v.narration AS "Narration", d.party AS "Party", s.account_no AS "AccountNo", s.owner_name AS "OwnerName",
                   vl.debit AS "Debit", vl.credit AS "Credit", v.reverses_voucher_id IS NOT NULL AS "IsReversal",
                   EXISTS (SELECT 1 FROM voucher r WHERE r.reverses_voucher_id = v.id) AS "IsReversed"
              FROM voucher_line vl
              JOIN voucher v ON v.id = vl.voucher_id
              LEFT JOIN sub_account s ON s.id = vl.sub_account_id
              LEFT JOIN voucher_detail d ON d.voucher_id = v.id
             WHERE vl.gl_code = @code AND (@all OR v.branch_id = @b) AND v.business_date BETWEEN @start AND @end
             ORDER BY v.business_date, v.id, vl.line_no
             LIMIT 5001
            """, args)).ToList();
        var truncated = raw.Count > max;
        if (truncated) raw = raw.Take(max).ToList();

        var running = opening;
        var lines = raw.Select(r =>
        {
            running += sign * (r.Debit - r.Credit);
            return new LedgerLineDto(r.VoucherId, r.VoucherNo, r.BusinessDate, r.EventCode, r.Narration, r.Party, r.AccountNo, r.OwnerName,
                r.Debit, r.Credit, running, r.IsReversal, r.IsReversed);
        }).ToList();
        var dr = raw.Sum(r => r.Debit);
        var cr = raw.Sum(r => r.Credit);
        return new LedgerDto(head.Code, head.NameEn, head.NameKn, head.Normal, head.IsControl, start, end, opening, dr, cr,
            opening + sign * (dr - cr), lines, truncated);
    }

    public static async Task<HeadDto> AddAsync(NpgsqlConnection conn, RequestContext ctx, NewHead req)
    {
        ctx.Require("settings.edit");
        var (nameEn, nameKn) = Names(req.NameEn, req.NameKn);
        var code = await conn.InTransactionAsync(async tx =>
        {
            var parent = await conn.QuerySingleOrDefaultAsync<(string Code, string Type, string Normal, string Report)>(
                $"SELECT p.code, p.account_type, p.normal_balance, p.report_line_code FROM gl_account p WHERE p.code = @code AND {OpenGroupsSql}",
                new { code = req.ParentCode }, tx);
            if (parent.Code is null) throw new DomainException("VALIDATION", "new heads can only be added under an open group");
            if (await conn.ExecuteScalarAsync<bool>(
                    "SELECT EXISTS (SELECT 1 FROM gl_account WHERE parent_code = @p AND lower(name_en) = lower(@nameEn))",
                    new { p = parent.Code, nameEn }, tx))
                throw DomainException.Conflict("HEAD_EXISTS", "A head with this name already exists in the group");
            var newCode = await conn.ExecuteScalarAsync<string>("SELECT next_ledger_code(@p)", new { p = parent.Code }, tx);
            await conn.ExecuteAsync(
                """
                INSERT INTO gl_account (code, parent_code, level, account_type, normal_balance, is_control, allow_manual, is_system,
                                        report_line_code, name_en, name_kn)
                VALUES (@newCode, @p, 3, @type, @normal, false, true, false, @report, @nameEn, @nameKn)
                """, new { newCode, p = parent.Code, type = parent.Type, normal = parent.Normal, report = parent.Report, nameEn, nameKn }, tx);
            await Audit.WriteAsync(conn, tx, ctx, "HEAD_ADDED", "gl_account", newCode, new { target = $"{newCode} {nameEn}" });
            return newCode!;
        });
        return (await ListAsync(conn, ctx, false)).First(h => h.Code == code);
    }

    public static async Task<HeadDto> UpdateAsync(NpgsqlConnection conn, RequestContext ctx, string code, HeadUpdate req)
    {
        ctx.Require("settings.edit");
        var (nameEn, nameKn) = Names(req.NameEn, req.NameKn);
        await conn.InTransactionAsync(async tx =>
        {
            var head = await conn.QuerySingleOrDefaultAsync<(string Code, bool IsSystem, string NameEn, string NameKn, bool IsActive)>(
                "SELECT code, is_system, name_en, name_kn, is_active FROM gl_account WHERE code = @code FOR UPDATE", new { code }, tx);
            if (head.Code is null) throw DomainException.NotFound("Account head");
            if (head.IsSystem) throw DomainException.Conflict("SYSTEM_HEAD", "Heads that come with the software cannot be changed");
            if (!req.IsActive && head.IsActive)
            {
                var balance = await conn.ExecuteScalarAsync<decimal>(
                    "SELECT coalesce(sum(debit - credit), 0) FROM voucher_line WHERE gl_code = @code", new { code }, tx);
                if (balance != 0) throw DomainException.Conflict("HEAD_HAS_BALANCE", $"This head still has a balance of {Math.Abs(balance):0.00}; bring it to zero first");
            }
            await conn.ExecuteAsync("UPDATE gl_account SET name_en = @nameEn, name_kn = @nameKn, is_active = @active WHERE code = @code",
                new { nameEn, nameKn, active = req.IsActive, code }, tx);
            var changes = new List<object>();
            if (head.NameEn != nameEn) changes.Add(new { field = "nameEn", from = head.NameEn, to = nameEn });
            if (head.NameKn != nameKn) changes.Add(new { field = "nameKn", from = head.NameKn, to = nameKn });
            if (head.IsActive != req.IsActive) changes.Add(new { field = "status", from = head.IsActive ? "active" : "closed", to = req.IsActive ? "active" : "closed" });
            await Audit.WriteAsync(conn, tx, ctx, "HEAD_UPDATED", "gl_account", code, new { target = $"{code} {nameEn}", changes });
            return 0;
        });
        return (await ListAsync(conn, ctx, false)).First(h => h.Code == code);
    }

    public static async Task<VoucherView> VoucherAsync(NpgsqlConnection conn, RequestContext ctx, long id)
    {
        ctx.Require("member.view");
        var v = await conn.QuerySingleOrDefaultAsync<VoucherHead>(
            """
            SELECT v.id AS "Id", v.voucher_no AS "VoucherNo", v.business_date AS "BusinessDate", v.voucher_type AS "VoucherType",
                   v.event_code AS "EventCode", v.narration AS "Narration", b.code AS "BranchCode", b.name_en AS "BranchNameEn",
                   b.name_kn AS "BranchNameKn", mk.full_name AS "MakerName", ck.full_name AS "CheckerName", v.posted_at AS "CreatedAt",
                   d.kind AS "Kind", d.party AS "Party", d.reference_no AS "ReferenceNo", d.payment_mode AS "PaymentMode",
                   d.instrument_no AS "InstrumentNo", d.line_notes::text AS "LineNotes", v.branch_id AS "BranchId",
                   v.reverses_voucher_id AS "ReversesId", rv.voucher_no AS "ReversesNo", rb.id AS "ReversedById", rb.voucher_no AS "ReversedByNo"
              FROM voucher v
              JOIN branch b ON b.id = v.branch_id
              JOIN app_user mk ON mk.id = v.maker_id
              LEFT JOIN app_user ck ON ck.id = v.checker_id
              LEFT JOIN voucher_detail d ON d.voucher_id = v.id
              LEFT JOIN voucher rv ON rv.id = v.reverses_voucher_id
              LEFT JOIN voucher rb ON rb.reverses_voucher_id = v.id
             WHERE v.id = @id
            """, new { id });
        if (v is null || (v.BranchId != ctx.BranchId && ctx.Role is not ("ADMIN" or "MANAGER" or "AUDITOR")))
            throw DomainException.NotFound("Voucher");

        var notes = new Dictionary<string, string>();
        if (v.LineNotes is { } json)
            foreach (var n in System.Text.Json.JsonDocument.Parse(json).RootElement.EnumerateArray())
                notes.TryAdd(n.GetProperty("gl").GetString()!, n.GetProperty("note").GetString()!);
        var lines = (await conn.QueryAsync<(string Gl, string NameEn, string NameKn, string? AccountNo, string? Owner, decimal Debit, decimal Credit)>(
            """
            SELECT vl.gl_code, g.name_en, g.name_kn, s.account_no, s.owner_name, vl.debit, vl.credit
              FROM voucher_line vl JOIN gl_account g ON g.code = vl.gl_code LEFT JOIN sub_account s ON s.id = vl.sub_account_id
             WHERE vl.voucher_id = @id ORDER BY vl.line_no
            """, new { id }))
            .Select(l => new VoucherViewLine(l.Gl, l.NameEn, l.NameKn, l.AccountNo, l.Owner, l.Debit, l.Credit, notes.GetValueOrDefault(l.Gl)))
            .ToList();
        return new VoucherView(v.Id, v.VoucherNo, v.BusinessDate, v.VoucherType, v.EventCode, v.Narration, v.BranchCode, v.BranchNameEn,
            v.BranchNameKn, v.MakerName, v.CheckerName, v.CreatedAt, v.Kind, v.Party, v.ReferenceNo, v.PaymentMode, v.InstrumentNo,
            v.ReversesId, v.ReversesNo, v.ReversedById, v.ReversedByNo, lines.Sum(l => l.Debit), lines);
    }

    private static void EnsureAllBranches(RequestContext ctx, bool allBranches)
    {
        if (allBranches && ctx.Role is not ("ADMIN" or "MANAGER" or "AUDITOR"))
            throw DomainException.Forbidden("Only managers and auditors can see all branches together");
    }

    private static (string, string) Names(string? en, string? kn)
    {
        var nameEn = (en ?? "").Trim();
        if (nameEn.Length is < 3 or > 120) throw new DomainException("VALIDATION", "name must be 3 to 120 characters");
        var nameKn = string.IsNullOrWhiteSpace(kn) ? nameEn : kn.Trim();
        if (nameKn.Length > 200) throw new DomainException("VALIDATION", "Kannada name is too long");
        return (nameEn, nameKn);
    }

    private sealed record HeadRow(string Code, string? ParentCode, int Level, string AccountType, string NormalBalance, bool IsControl,
        bool AllowManual, bool IsSystem, bool IsActive, string NameEn, string NameKn, decimal Debit, decimal Credit, bool CanAddUnder);

    private sealed record RawLine(long VoucherId, string VoucherNo, DateOnly BusinessDate, string EventCode, string? Narration,
        string? Party, string? AccountNo, string? OwnerName, decimal Debit, decimal Credit, bool IsReversal, bool IsReversed);

    private sealed record VoucherHead(long Id, string VoucherNo, DateOnly BusinessDate, string VoucherType, string EventCode, string? Narration,
        string BranchCode, string BranchNameEn, string BranchNameKn, string MakerName, string? CheckerName, DateTime CreatedAt,
        string? Kind, string? Party, string? ReferenceNo, string? PaymentMode, string? InstrumentNo, string? LineNotes, short BranchId,
        long? ReversesId, string? ReversesNo, long? ReversedById, string? ReversedByNo);
}

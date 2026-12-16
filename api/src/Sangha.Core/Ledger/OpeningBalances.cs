using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Dapper;
using Npgsql;
using Sangha.Core.Common;
using Sangha.Core.Data;

namespace Sangha.Core.Ledger;

public sealed record OpeningHead(string Code, string ParentCode, string GroupEn, string GroupKn, string NameEn, string NameKn,
    string AccountType, string NormalBalance, bool IsControl, bool Editable, decimal Debit, decimal Credit, string? Note);

public sealed record OpeningMemberTotals(int Members, int ShareAccounts, decimal Shares, int SavingsAccounts, decimal Savings);

public sealed record OpeningCheck(string Code, bool Ok, string? Detail);

public sealed record OpeningDto(long BranchId, string BranchCode, string Status, DateOnly? AsOf, bool BranchStarted, bool CanPost,
    long? VoucherId, string? VoucherNo, DateTime? PostedAt, string? PostedBy, decimal TotalDebit, decimal TotalCredit,
    OpeningMemberTotals Members, IReadOnlyList<OpeningHead> Heads, IReadOnlyList<OpeningCheck> Checks);

public sealed record OpeningHeadInput(string GlCode, decimal? Debit, decimal? Credit, string? Note);
public sealed record OpeningDraftInput(DateOnly AsOf, IReadOnlyList<OpeningHeadInput>? Heads);

/// <summary>One member from the old books. Dates as DD-MM-YYYY or YYYY-MM-DD, as spreadsheets save them.</summary>
public sealed record ImportMemberRow(string? OldMemberNo, string? NameEn, string? NameKn, string? FatherOrSpouse, string? Gender,
    string? DateOfBirth, string? Phone, string? AddressKn, string? AddressEn, string? JoinedOn, string? Shares, string? ShareAmount,
    string? SavingsBalance);

public sealed record ImportInput(IReadOnlyList<ImportMemberRow> Rows, bool DryRun);
public sealed record ImportRowError(int Row, string Field, string Message);
public sealed record ImportResult(bool Imported, int Rows, int Errors, decimal Shares, decimal Savings, IReadOnlyList<ImportRowError> Problems);
public sealed record PostOpeningInput(string Confirm);

/// <summary>
/// Bringing a branch's books into the software. Members come from the old register with their old numbers;
/// heads are typed from the old trial balance. Everything stays a draft until the administrator posts it once,
/// as a single OPENING voucher on the "as on" date, before the branch opens its first business day.
/// </summary>
public static partial class OpeningBalances
{
    private const int MaxImportRows = 5000;

    public static async Task<OpeningDto> GetAsync(NpgsqlConnection conn, RequestContext ctx)
    {
        if (!ctx.Can("settings.edit") && !ctx.Can("report.view")) throw DomainException.Forbidden();
        return await LoadAsync(conn, null, ctx);
    }

    public static async Task<OpeningDto> SaveDraftAsync(NpgsqlConnection conn, RequestContext ctx, OpeningDraftInput req)
    {
        ctx.Require("settings.edit");
        await conn.InTransactionAsync(async tx =>
        {
            await EnsureOpenForDraftAsync(conn, tx, ctx);
            var latestJoin = await conn.ExecuteScalarAsync<DateOnly?>(
                "SELECT max(joined_on) FROM member WHERE home_branch_id = @b AND old_account_no IS NOT NULL", new { b = ctx.BranchId }, tx);
            if (latestJoin is { } j && req.AsOf < j)
                throw new DomainException("VALIDATION", $"the date cannot be before the last joining date in the imported members ({j:dd-MM-yyyy})");
            if (req.AsOf > DateOnly.FromDateTime(DateTime.Today).AddDays(366)) throw new DomainException("VALIDATION", "the date is too far ahead");

            var heads = (await conn.QueryAsync<(string Code, bool Postable, bool Control, bool Active)>(
                "SELECT code, is_postable, is_control, is_active FROM gl_account", transaction: tx)).ToDictionary(h => h.Code);
            var errors = new List<string>();
            var lines = new List<(string Gl, decimal Dr, decimal Cr, string? Note)>();
            foreach (var h in req.Heads ?? [])
            {
                var dr = h.Debit ?? 0; var cr = h.Credit ?? 0;
                if (dr == 0 && cr == 0) continue;
                if (!heads.TryGetValue(h.GlCode ?? "", out var g) || !g.Postable || !g.Active) { errors.Add($"{h.GlCode}: not a ledger head"); continue; }
                if (g.Control) { errors.Add($"{h.GlCode}: comes from members' accounts, not typed"); continue; }
                if (dr < 0 || cr < 0 || decimal.Round(dr, 2) != dr || decimal.Round(cr, 2) != cr || dr > 10_000_000_000m || cr > 10_000_000_000m)
                { errors.Add($"{h.GlCode}: amount must be positive with at most two decimals"); continue; }
                if (dr > 0 && cr > 0) { errors.Add($"{h.GlCode}: enter either debit or credit, not both"); continue; }
                var note = string.IsNullOrWhiteSpace(h.Note) ? null : h.Note.Trim();
                if (note is { Length: > 200 }) { errors.Add($"{h.GlCode}: note is too long"); continue; }
                lines.Add((h.GlCode!, dr, cr, note));
            }
            if (lines.GroupBy(l => l.Gl).Any(g => g.Count() > 1)) errors.Add("a head appears twice");
            if (errors.Count > 0) throw new DomainException("VALIDATION", string.Join("; ", errors));

            await conn.ExecuteAsync(
                """
                INSERT INTO opening_batch (branch_id, as_of, updated_by) VALUES (@b, @asOf, @u)
                ON CONFLICT (branch_id) DO UPDATE SET as_of = EXCLUDED.as_of, updated_by = EXCLUDED.updated_by, updated_at = now()
                """, new { b = ctx.BranchId, asOf = req.AsOf, u = ctx.UserId }, tx);
            await conn.ExecuteAsync("DELETE FROM opening_head_line WHERE branch_id = @b", new { b = ctx.BranchId }, tx);
            foreach (var l in lines)
                await conn.ExecuteAsync(
                    "INSERT INTO opening_head_line (branch_id, gl_code, debit, credit, note) VALUES (@b, @gl, @dr, @cr, @note)",
                    new { b = ctx.BranchId, gl = l.Gl, dr = l.Dr, cr = l.Cr, note = l.Note }, tx);
            await Audit.WriteAsync(conn, tx, ctx, "OPENING_SAVED", "branch", ctx.BranchCode,
                new { asOf = req.AsOf.ToString("dd-MM-yyyy"), heads = lines.Count });
            return 0;
        });
        return await LoadAsync(conn, null, ctx);
    }

    // ------------------------------------------------------------------ members from the old register

    public static async Task<ImportResult> ImportMembersAsync(NpgsqlConnection conn, RequestContext ctx, ImportInput req)
    {
        ctx.Require("settings.edit");
        if (req.Rows is null || req.Rows.Count == 0) throw new DomainException("VALIDATION", "the file has no member rows");
        if (req.Rows.Count > MaxImportRows) throw new DomainException("VALIDATION", $"import at most {MaxImportRows} members at a time");

        return await conn.InTransactionAsync(async tx =>
        {
            await EnsureOpenForDraftAsync(conn, tx, ctx);
            var batch = await conn.QuerySingleOrDefaultAsync<DateOnly?>("SELECT as_of FROM opening_batch WHERE branch_id = @b", new { b = ctx.BranchId }, tx)
                        ?? throw new DomainException("AS_OF_REQUIRED", "Set the opening date first, then import members");
            var share = await ProductAsync(conn, tx, "SHARE");
            var savings = await ProductAsync(conn, tx, "SAVINGS");
            var faceValue = JsonDocument.Parse(share.Rules).RootElement.TryGetProperty("face_value", out var fv) ? fv.GetDecimal() : 100m;
            var existing = (await conn.QueryAsync<string>(
                "SELECT old_account_no FROM member WHERE home_branch_id = @b AND old_account_no IS NOT NULL", new { b = ctx.BranchId }, tx))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            var problems = new List<ImportRowError>();
            var parsed = new List<Parsed>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (var i = 0; i < req.Rows.Count; i++)
            {
                var r = req.Rows[i];
                var row = i + 2; // the spreadsheet's own row number: row 1 is the header
                void Bad(string field, string message) => problems.Add(new ImportRowError(row, field, message));

                var oldNo = Clean(r.OldMemberNo);
                if (oldNo is null) Bad("old_member_no", "required");
                else if (oldNo.Length > 40) Bad("old_member_no", "too long");
                else if (!seen.Add(oldNo)) Bad("old_member_no", "appears twice in the file");
                else if (existing.Contains(oldNo)) Bad("old_member_no", "already imported");

                var nameEn = Clean(r.NameEn);
                if (nameEn is null || nameEn.Length < 2) Bad("name_en", "required");
                else if (nameEn.Length > 120) Bad("name_en", "too long");
                var nameKn = Clean(r.NameKn);
                if (nameKn is { Length: > 200 }) Bad("name_kn", "too long");
                var father = Clean(r.FatherOrSpouse);
                if (father is { Length: > 120 }) Bad("father_or_spouse", "too long");

                var gender = Clean(r.Gender)?.ToUpperInvariant() switch
                {
                    null => null, "M" or "MALE" or "ಪು" or "ಪುರುಷ" => "M", "F" or "FEMALE" or "ಸ್ತ್ರೀ" or "ಮ" or "ಮಹಿಳೆ" => "F", "O" or "OTHER" => "O", _ => "?"
                };
                if (gender == "?") { Bad("gender", "use M, F or O"); gender = null; }

                var joined = ParseDate(r.JoinedOn);
                if (Clean(r.JoinedOn) is null) Bad("joined_on", "required");
                else if (joined is null) Bad("joined_on", "not a date; use DD-MM-YYYY");
                else if (joined > batch) Bad("joined_on", $"after the opening date {batch:dd-MM-yyyy}");

                var dob = ParseDate(r.DateOfBirth);
                if (Clean(r.DateOfBirth) is not null && dob is null) Bad("date_of_birth", "not a date; use DD-MM-YYYY");
                else if (dob is { } d && (d > DateOnly.FromDateTime(DateTime.Today) || d.Year < 1900)) Bad("date_of_birth", "not a possible date");

                var phone = Clean(r.Phone)?.Replace(" ", "").Replace("-", "");
                if (phone is { Length: 12 } && phone.StartsWith("91")) phone = phone[2..];
                if (phone is { Length: 13 } && phone.StartsWith("+91")) phone = phone[3..];
                if (phone is not null && !PhoneRx().IsMatch(phone)) Bad("phone", "must be a 10-digit mobile number");

                var shares = ParseInt(r.Shares, out var sharesBad);
                if (sharesBad) Bad("shares", "must be a whole number");
                var shareAmount = ParseMoney(r.ShareAmount, out var shareAmtBad);
                if (shareAmtBad) Bad("share_amount", "must be an amount with at most two decimals");
                if (shareAmount is null && shares is > 0) shareAmount = shares * faceValue;
                if (shares is null && shareAmount is > 0 && shareAmount % faceValue == 0) shares = (int)(shareAmount / faceValue);
                if (shareAmount is > 0 && shares is > 0 && shareAmount != shares * faceValue)
                    Bad("share_amount", $"does not match {shares} shares of {faceValue:0.##}");

                var sb = ParseMoney(r.SavingsBalance, out var sbBad);
                if (sbBad) Bad("savings_balance", "must be an amount with at most two decimals");
                if ((shareAmount ?? 0) == 0 && (sb ?? 0) == 0) Bad("shares", "a member needs shares or a savings balance");

                parsed.Add(new Parsed(oldNo ?? "", nameEn ?? "", nameKn, father, gender, dob, phone, Clean(r.AddressKn), Clean(r.AddressEn),
                    joined ?? batch, shareAmount ?? 0, sb ?? 0));
            }

            var totals = (parsed.Sum(p => p.ShareAmount), parsed.Sum(p => p.Savings));
            if (problems.Count > 0 || req.DryRun)
                return new ImportResult(false, parsed.Count, problems.Count, totals.Item1, totals.Item2, problems.Take(500).ToList());

            foreach (var p in parsed)
            {
                var memberId = await conn.ExecuteScalarAsync<long>(
                    """
                    INSERT INTO member (member_no, home_branch_id, name_en, name_kn, father_or_spouse, gender, date_of_birth, phone,
                                        address_en, address_kn, joined_on, old_account_no, created_by)
                    VALUES (next_member_no(@b), @b, @nameEn, @nameKn, @father, @gender, @dob, @phone, @addrEn, @addrKn, @joined, @oldNo, @u)
                    RETURNING id
                    """, new
                    {
                        b = ctx.BranchId, p.NameEn, p.NameKn, father = p.Father, p.Gender, dob = p.Dob, p.Phone, addrEn = p.AddressEn,
                        addrKn = p.AddressKn, joined = p.Joined, oldNo = p.OldNo, u = ctx.UserId,
                    }, tx);
                if (p.ShareAmount > 0) await OpenWithBalanceAsync(memberId, p.NameEn, share, p.ShareAmount, p.Joined);
                if (p.Savings > 0) await OpenWithBalanceAsync(memberId, p.NameEn, savings, p.Savings, p.Joined);
            }
            await conn.ExecuteAsync("UPDATE opening_batch SET updated_by = @u, updated_at = now() WHERE branch_id = @b", new { b = ctx.BranchId, u = ctx.UserId }, tx);
            await Audit.WriteAsync(conn, tx, ctx, "MEMBERS_IMPORTED", "branch", ctx.BranchCode,
                new { rows = parsed.Count, shares = totals.Item1, savings = totals.Item2 });
            return new ImportResult(true, parsed.Count, 0, totals.Item1, totals.Item2, []);

            async Task OpenWithBalanceAsync(long memberId, string owner, ProductRow product, decimal amount, DateOnly joined)
            {
                var accountId = await conn.ExecuteScalarAsync<long>(
                    """
                    INSERT INTO sub_account (account_no, branch_id, owner_type, member_id, product_id, owner_name, control_gl_code, opened_on)
                    VALUES (next_account_no(@prefix, @b), @b, 'MEMBER', @memberId, @productId, @owner, @gl, @joined) RETURNING id
                    """, new { prefix = product.AccountPrefix, b = ctx.BranchId, memberId, productId = product.Id, owner, gl = product.ControlGl, joined }, tx);
                await conn.ExecuteAsync("INSERT INTO account_balance (sub_account_id) VALUES (@accountId) ON CONFLICT DO NOTHING", new { accountId }, tx);
                await conn.ExecuteAsync("INSERT INTO opening_account_line (sub_account_id, branch_id, amount) VALUES (@accountId, @b, @amount)",
                    new { accountId, b = ctx.BranchId, amount }, tx);
            }
        });
    }

    /// <summary>Takes back an import before posting: the imported members and their accounts are removed.</summary>
    public static async Task<OpeningDto> ClearImportAsync(NpgsqlConnection conn, RequestContext ctx)
    {
        ctx.Require("settings.edit");
        await conn.InTransactionAsync(async tx =>
        {
            await EnsureOpenForDraftAsync(conn, tx, ctx);
            var ids = (await conn.QueryAsync<long>(
                "SELECT sub_account_id FROM opening_account_line WHERE branch_id = @b", new { b = ctx.BranchId }, tx)).ToArray();
            var members = (await conn.QueryAsync<long>(
                "SELECT DISTINCT member_id FROM sub_account WHERE id = ANY(@ids)", new { ids }, tx)).ToArray();
            // Nothing has been posted to these accounts (the branch has not started), so they can go without a trace in the books
            await conn.ExecuteAsync("DELETE FROM opening_account_line WHERE branch_id = @b", new { b = ctx.BranchId }, tx);
            await conn.ExecuteAsync("DELETE FROM account_balance WHERE sub_account_id = ANY(@ids)", new { ids }, tx);
            await conn.ExecuteAsync("DELETE FROM sub_account WHERE id = ANY(@ids)", new { ids }, tx);
            await conn.ExecuteAsync("DELETE FROM member WHERE id = ANY(@members) AND NOT EXISTS (SELECT 1 FROM sub_account s WHERE s.member_id = member.id)",
                new { members }, tx);
            await Audit.WriteAsync(conn, tx, ctx, "MEMBERS_IMPORT_CLEARED", "branch", ctx.BranchCode, new { rows = members.Length });
            return 0;
        });
        return await LoadAsync(conn, null, ctx);
    }

    // ------------------------------------------------------------------ posting

    public static async Task<OpeningDto> PostAsync(NpgsqlConnection conn, RequestContext ctx, PostOpeningInput req)
    {
        if (!ctx.Can("*")) throw DomainException.Forbidden("Only the administrator can post opening balances");
        if (req.Confirm?.Trim().ToUpperInvariant() != "POST") throw new DomainException("VALIDATION", "type POST to confirm");
        await conn.InTransactionAsync(async tx =>
        {
            await conn.ExecuteAsync("SELECT 1 FROM opening_batch WHERE branch_id = @b FOR UPDATE", new { b = ctx.BranchId }, tx);
            var state = await LoadAsync(conn, tx, ctx);
            var failed = state.Checks.Where(c => !c.Ok).ToList();
            if (failed.Count > 0)
                throw DomainException.Conflict("OPENING_NOT_READY", "Opening balances are not ready: " + string.Join("; ", failed.Select(f => f.Detail ?? f.Code)));
            var asOf = state.AsOf!.Value;

            var lines = new List<PostingLine>();
            foreach (var h in await conn.QueryAsync<(string Gl, decimal Dr, decimal Cr)>(
                         "SELECT gl_code, debit, credit FROM opening_head_line WHERE branch_id = @b ORDER BY gl_code", new { b = ctx.BranchId }, tx))
                lines.Add(h.Dr > 0 ? PostingLine.Dr(h.Gl, h.Dr) : PostingLine.Cr(h.Gl, h.Cr));
            foreach (var a in await conn.QueryAsync<(string Gl, string AccountNo, decimal Amount, string Normal)>(
                         """
                         SELECT s.control_gl_code, s.account_no, o.amount, g.normal_balance
                           FROM opening_account_line o JOIN sub_account s ON s.id = o.sub_account_id JOIN gl_account g ON g.code = s.control_gl_code
                          WHERE o.branch_id = @b ORDER BY s.control_gl_code, s.account_no
                         """, new { b = ctx.BranchId }, tx))
                lines.Add(a.Normal == "D" ? PostingLine.Dr(a.Gl, a.Amount, a.AccountNo) : PostingLine.Cr(a.Gl, a.Amount, a.AccountNo));

            // The opening voucher sits on its own day, opened and closed at once, so the first working day comes after it
            await conn.ExecuteAsync("SELECT open_day(@b, @asOf, @u)", new { b = ctx.BranchId, asOf, u = ctx.UserId }, tx);
            var voucher = await LedgerService.PostAsync(conn, tx, ctx.BranchId, asOf, VoucherTypes.Transfer, "OPENING",
                $"Opening balances as on {asOf:dd-MM-yyyy}", $"OPENING-{ctx.BranchId}", ctx.UserId, lines);
            await conn.ExecuteAsync("SET CONSTRAINTS ALL IMMEDIATE", transaction: tx);
            await conn.ExecuteAsync("SELECT close_day(@b, @asOf, @u, false)", new { b = ctx.BranchId, asOf, u = ctx.UserId }, tx);
            await conn.ExecuteAsync(
                "UPDATE opening_batch SET status = 'POSTED', voucher_id = @v, posted_by = @u, posted_at = now() WHERE branch_id = @b",
                new { b = ctx.BranchId, v = voucher.Id, u = ctx.UserId }, tx);
            await Audit.WriteAsync(conn, tx, ctx, "OPENING_POSTED", "voucher", voucher.VoucherNo,
                new { asOf = asOf.ToString("dd-MM-yyyy"), amount = state.TotalDebit, lines = lines.Count });
            return 0;
        });
        return await LoadAsync(conn, null, ctx);
    }

    // ------------------------------------------------------------------ state and checks

    private static async Task<OpeningDto> LoadAsync(NpgsqlConnection conn, NpgsqlTransaction? tx, RequestContext ctx)
    {
        var b = ctx.BranchId;
        var batch = await conn.QuerySingleOrDefaultAsync<(DateOnly AsOf, string Status, long? VoucherId, DateTime? PostedAt, long? PostedBy)>(
            "SELECT as_of, status, voucher_id, posted_at, posted_by FROM opening_batch WHERE branch_id = @b", new { b }, tx);
        var hasBatch = batch.Status is not null;
        var started = await conn.ExecuteScalarAsync<bool>("SELECT EXISTS (SELECT 1 FROM business_day WHERE branch_id = @b)", new { b }, tx);
        var voucherNo = batch.VoucherId is { } vid ? await conn.ExecuteScalarAsync<string>("SELECT voucher_no FROM voucher WHERE id = @vid", new { vid }, tx) : null;
        var postedBy = batch.PostedBy is { } pb ? await conn.ExecuteScalarAsync<string>("SELECT full_name FROM app_user WHERE id = @pb", new { pb }, tx) : null;

        var members = await conn.QuerySingleAsync<OpeningMemberTotals>(
            """
            SELECT count(DISTINCT s.member_id)::int AS "Members",
                   count(*) FILTER (WHERE g.code = '1101')::int AS "ShareAccounts", coalesce(sum(o.amount) FILTER (WHERE g.code = '1101'), 0) AS "Shares",
                   count(*) FILTER (WHERE g.code = '2101')::int AS "SavingsAccounts", coalesce(sum(o.amount) FILTER (WHERE g.code = '2101'), 0) AS "Savings"
              FROM opening_account_line o JOIN sub_account s ON s.id = o.sub_account_id JOIN gl_account g ON g.code = s.control_gl_code
             WHERE o.branch_id = @b
            """, new { b }, tx);
        var controlTotals = (await conn.QueryAsync<(string Gl, decimal Amount)>(
            """
            SELECT s.control_gl_code, sum(o.amount) FROM opening_account_line o JOIN sub_account s ON s.id = o.sub_account_id
             WHERE o.branch_id = @b GROUP BY s.control_gl_code
            """, new { b }, tx)).ToDictionary(x => x.Gl, x => x.Amount);
        var typed = (await conn.QueryAsync<(string Gl, decimal Dr, decimal Cr, string? Note)>(
            "SELECT gl_code, debit, credit, note FROM opening_head_line WHERE branch_id = @b", new { b }, tx)).ToDictionary(x => x.Gl);

        var heads = (await conn.QueryAsync<HeadRow>(
            """
            SELECT g.code AS "Code", p.code AS "ParentCode", p.name_en AS "GroupEn", p.name_kn AS "GroupKn", g.name_en AS "NameEn",
                   g.name_kn AS "NameKn", g.account_type AS "AccountType", g.normal_balance AS "NormalBalance", g.is_control AS "IsControl"
              FROM gl_account g JOIN gl_account p ON p.code = g.parent_code
             WHERE g.level = 3 AND g.is_active
             ORDER BY g.code
            """, transaction: tx)).Select(h =>
        {
            decimal dr = 0, cr = 0; string? note = null;
            if (h.IsControl)
            {
                var amt = controlTotals.GetValueOrDefault(h.Code);
                if (h.NormalBalance == "D") dr = amt; else cr = amt;
            }
            else if (typed.TryGetValue(h.Code, out var t)) { dr = t.Dr; cr = t.Cr; note = t.Note; }
            return new OpeningHead(h.Code, h.ParentCode, h.GroupEn, h.GroupKn, h.NameEn, h.NameKn, h.AccountType, h.NormalBalance, h.IsControl,
                !h.IsControl, dr, cr, note);
        }).ToList();

        var totalDr = heads.Sum(h => h.Debit);
        var totalCr = heads.Sum(h => h.Credit);
        var posted = batch.Status == "POSTED";
        var checks = new List<OpeningCheck>
        {
            new("AS_OF", hasBatch, hasBatch ? null : "set the opening date"),
            new("NOT_STARTED", posted || !started, posted || !started ? null : "this branch has already started work; opening balances can only be posted before its first day"),
            new("HAS_LINES", totalDr > 0, totalDr > 0 ? null : "enter at least one balance"),
            new("BALANCED", totalDr == totalCr, totalDr == totalCr ? null : $"debits {totalDr:0.00} and credits {totalCr:0.00} differ by {Math.Abs(totalDr - totalCr):0.00}"),
            new("NOT_POSTED", !posted, posted ? "already posted" : null),
        };
        var canPost = !posted && checks.All(c => c.Ok) && ctx.Can("*");
        return new OpeningDto(b, ctx.BranchCode, hasBatch ? batch.Status : "NONE", hasBatch ? batch.AsOf : null, started, canPost,
            batch.VoucherId, voucherNo, batch.PostedAt, postedBy, totalDr, totalCr, members, heads, checks);
    }

    private static async Task EnsureOpenForDraftAsync(NpgsqlConnection conn, NpgsqlTransaction tx, RequestContext ctx)
    {
        var posted = await conn.ExecuteScalarAsync<bool>(
            "SELECT EXISTS (SELECT 1 FROM opening_batch WHERE branch_id = @b AND status = 'POSTED')", new { b = ctx.BranchId }, tx);
        if (posted) throw DomainException.Conflict("OPENING_POSTED", "Opening balances of this branch are already posted; correct them with vouchers");
        var started = await conn.ExecuteScalarAsync<bool>("SELECT EXISTS (SELECT 1 FROM business_day WHERE branch_id = @b)", new { b = ctx.BranchId }, tx);
        if (started) throw DomainException.Conflict("BRANCH_STARTED", "This branch has already started work; opening balances can only be entered before its first day");
    }

    private static async Task<ProductRow> ProductAsync(NpgsqlConnection conn, NpgsqlTransaction tx, string kind) =>
        await conn.QuerySingleOrDefaultAsync<ProductRow>(
            """
            SELECT id AS "Id", control_gl_code AS "ControlGl", account_prefix AS "AccountPrefix", rules::text AS "Rules"
              FROM product WHERE kind = @kind AND is_active ORDER BY id LIMIT 1
            """, new { kind }, tx)
        ?? throw new DomainException("PRODUCT_MISSING", $"No active {kind.ToLowerInvariant()} product is set up");

    private static DateOnly? ParseDate(string? s)
    {
        var v = Clean(s);
        if (v is null) return null;
        string[] formats = ["dd-MM-yyyy", "d-M-yyyy", "dd/MM/yyyy", "d/M/yyyy", "dd.MM.yyyy", "yyyy-MM-dd"];
        return DateOnly.TryParseExact(v, formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;
    }

    private static int? ParseInt(string? s, out bool bad)
    {
        bad = false;
        var v = Clean(s)?.Replace(",", "");
        if (v is null) return null;
        if (int.TryParse(v, NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n <= 1_000_000) return n;
        bad = true; return null;
    }

    private static decimal? ParseMoney(string? s, out bool bad)
    {
        bad = false;
        var v = Clean(s)?.Replace(",", "").Replace("₹", "").Trim();
        if (v is null) return null;
        if (decimal.TryParse(v, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var d) && decimal.Round(d, 2) == d && d <= 10_000_000_000m) return d;
        bad = true; return null;
    }

    private static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    [GeneratedRegex("^[6-9][0-9]{9}$")] private static partial Regex PhoneRx();

    private sealed record Parsed(string OldNo, string NameEn, string? NameKn, string? Father, string? Gender, DateOnly? Dob, string? Phone,
        string? AddressKn, string? AddressEn, DateOnly Joined, decimal ShareAmount, decimal Savings);

    private sealed record HeadRow(string Code, string ParentCode, string GroupEn, string GroupKn, string NameEn, string NameKn,
        string AccountType, string NormalBalance, bool IsControl);

    private sealed record ProductRow(short Id, string ControlGl, string AccountPrefix, string Rules);
}

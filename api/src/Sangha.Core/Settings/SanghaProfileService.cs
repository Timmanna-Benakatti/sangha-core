using System.Text.RegularExpressions;
using Dapper;
using Npgsql;
using Sangha.Core.Common;
using Sangha.Core.Data;
using Sangha.Core.Ledger;

namespace Sangha.Core.Settings;

public sealed record BranchProfile(long Id, string Code, string NameEn, string NameKn, bool IsHeadOffice, string Status,
    string? AddressEn, string? AddressKn, string? PinCode, string? Phone);

public sealed record SanghaProfileDto(string Code, string NameEn, string NameKn, string RegisteredAct, string? RegistrationNo,
    DateOnly? RegisteredOn, string? AddressEn, string? AddressKn, string? PinCode, string? Phone, string? Email, string? Pan, string? Tan,
    bool HasLogo, long Version, IReadOnlyList<BranchProfile> Branches);

public sealed record ProfileUpdate(string NameEn, string NameKn, string RegisteredAct, string? RegistrationNo, DateOnly? RegisteredOn,
    string? AddressEn, string? AddressKn, string? PinCode, string? Phone, string? Email, string? Pan, string? Tan);

public sealed record BranchUpdate(string NameEn, string NameKn, string? AddressEn, string? AddressKn, string? PinCode, string? Phone);

public sealed record LogoInput(string ContentType, string Base64);

public sealed record NewBranch(string Code, string NameEn, string NameKn, DateOnly? OpenedOn, string? AddressEn, string? AddressKn,
    string? PinCode, string? Phone);

/// <summary>
/// The sangha's letterhead details: who it is, where, how to reach it. Contact details are kept by managers;
/// the legal identity (name, Act, registration) only by an administrator.
/// </summary>
public static partial class SanghaProfileService
{
    private const int MaxLogoBytes = 300 * 1024;
    private static readonly string[] Acts = ["KCS_1959", "SOUHARDA_1997"];

    public static async Task<SanghaProfileDto> GetAsync(NpgsqlConnection conn, RequestContext ctx)
    {
        var p = await conn.QuerySingleAsync<Row>(
            """
            SELECT code AS "Code", name_en AS "NameEn", name_kn AS "NameKn", registered_act AS "RegisteredAct",
                   registration_no AS "RegistrationNo", registered_on AS "RegisteredOn", address_en AS "AddressEn",
                   address_kn AS "AddressKn", pin_code AS "PinCode", phone AS "Phone", email AS "Email", pan AS "Pan", tan AS "Tan",
                   logo IS NOT NULL AS "HasLogo", (extract(epoch FROM updated_at) * 1000)::bigint AS "Version"
              FROM sangha_profile
            """);
        var branches = (await conn.QueryAsync<BranchProfile>(
            """
            SELECT id::bigint AS "Id", code AS "Code", name_en AS "NameEn", name_kn AS "NameKn", is_head_office AS "IsHeadOffice",
                   status AS "Status", address_en AS "AddressEn", address_kn AS "AddressKn", pin_code AS "PinCode", phone AS "Phone"
              FROM branch ORDER BY is_head_office DESC, code
            """)).ToList();
        return new SanghaProfileDto(p.Code, p.NameEn, p.NameKn, p.RegisteredAct, p.RegistrationNo, p.RegisteredOn, p.AddressEn,
            p.AddressKn, p.PinCode, p.Phone, p.Email, p.Pan, p.Tan, p.HasLogo, p.Version, branches);
    }

    public static async Task<SanghaProfileDto> UpdateAsync(NpgsqlConnection conn, RequestContext ctx, ProfileUpdate req)
    {
        ctx.Require("settings.edit");
        var errors = new List<string>();
        var nameEn = Text(req.NameEn, 3, 200, "name in English", errors);
        var nameKn = Text(req.NameKn, 3, 300, "name in Kannada", errors);
        if (!Acts.Contains(req.RegisteredAct)) errors.Add("choose the Act the sangha is registered under");
        var regNo = Text(req.RegistrationNo, 0, 60, "registration number", errors);
        if (req.RegisteredOn is { } on && on > DateOnly.FromDateTime(DateTime.Today)) errors.Add("registration date cannot be in the future");
        var addrEn = Text(req.AddressEn, 0, 400, "address", errors);
        var addrKn = Text(req.AddressKn, 0, 600, "address in Kannada", errors);
        var pin = Pin(req.PinCode, errors);
        var phone = Phone(req.Phone, errors);
        var email = Clean(req.Email)?.ToLowerInvariant();
        if (email is not null && (!EmailRx().IsMatch(email) || email.Length > 120)) errors.Add("email is invalid");
        var pan = Clean(req.Pan)?.ToUpperInvariant();
        if (pan is not null && !PanRx().IsMatch(pan)) errors.Add("PAN must look like AAAAA9999A");
        var tan = Clean(req.Tan)?.ToUpperInvariant();
        if (tan is not null && !TanRx().IsMatch(tan)) errors.Add("TAN must look like AAAA99999A");
        if (errors.Count > 0) throw new DomainException("VALIDATION", string.Join("; ", errors));

        await conn.InTransactionAsync(async tx =>
        {
            var before = await conn.QuerySingleAsync<Row>(
                """
                SELECT code AS "Code", name_en AS "NameEn", name_kn AS "NameKn", registered_act AS "RegisteredAct",
                       registration_no AS "RegistrationNo", registered_on AS "RegisteredOn", address_en AS "AddressEn",
                       address_kn AS "AddressKn", pin_code AS "PinCode", phone AS "Phone", email AS "Email", pan AS "Pan", tan AS "Tan",
                       false AS "HasLogo", 0::bigint AS "Version"
                  FROM sangha_profile FOR UPDATE
                """, transaction: tx);
            var legalChanged = before.NameEn != nameEn || before.NameKn != nameKn || before.RegisteredAct != req.RegisteredAct
                               || before.RegistrationNo != regNo || before.RegisteredOn != req.RegisteredOn;
            if (legalChanged && !ctx.Can("*"))
                throw DomainException.Forbidden("Only an administrator can change the sangha's name, Act or registration");

            await conn.ExecuteAsync(
                """
                UPDATE sangha_profile SET name_en = @nameEn, name_kn = @nameKn, registered_act = @act, registration_no = @regNo,
                       registered_on = @regOn, address_en = @addrEn, address_kn = @addrKn, pin_code = @pin, phone = @phone,
                       email = @email, pan = @pan, tan = @tan, updated_at = now()
                """, new { nameEn, nameKn, act = req.RegisteredAct, regNo, regOn = req.RegisteredOn, addrEn, addrKn, pin, phone, email, pan, tan }, tx);

            var changes = new List<object>();
            void Diff(string field, object? from, object? to) { if (!Equals(from, to)) changes.Add(new { field, from = from?.ToString(), to = to?.ToString() }); }
            Diff("nameEn", before.NameEn, nameEn); Diff("nameKn", before.NameKn, nameKn); Diff("registeredAct", before.RegisteredAct, req.RegisteredAct);
            Diff("registrationNo", before.RegistrationNo, regNo); Diff("registeredOn", before.RegisteredOn, req.RegisteredOn);
            Diff("addressEn", before.AddressEn, addrEn); Diff("addressKn", before.AddressKn, addrKn); Diff("pinCode", before.PinCode, pin);
            Diff("phone", before.Phone, phone); Diff("email", before.Email, email); Diff("pan", before.Pan, pan); Diff("tan", before.Tan, tan);
            if (changes.Count > 0)
                await Audit.WriteAsync(conn, tx, ctx, "SETTING_CHANGED", "sangha_profile", "1", new { section = "PROFILE", changes });
            return 0;
        });
        return await GetAsync(conn, ctx);
    }

    public static async Task<SanghaProfileDto> UpdateBranchAsync(NpgsqlConnection conn, RequestContext ctx, long branchId, BranchUpdate req)
    {
        ctx.Require("settings.edit");
        var errors = new List<string>();
        var nameEn = Text(req.NameEn, 3, 120, "branch name in English", errors);
        var nameKn = Text(req.NameKn, 2, 200, "branch name in Kannada", errors);
        var addrEn = Text(req.AddressEn, 0, 400, "address", errors);
        var addrKn = Text(req.AddressKn, 0, 600, "address in Kannada", errors);
        var pin = Pin(req.PinCode, errors);
        var phone = Phone(req.Phone, errors);
        if (errors.Count > 0) throw new DomainException("VALIDATION", string.Join("; ", errors));

        await conn.InTransactionAsync(async tx =>
        {
            var b = await conn.QuerySingleOrDefaultAsync<BranchProfile>(
                """
                SELECT id::bigint AS "Id", code AS "Code", name_en AS "NameEn", name_kn AS "NameKn", is_head_office AS "IsHeadOffice",
                       status AS "Status", address_en AS "AddressEn", address_kn AS "AddressKn", pin_code AS "PinCode", phone AS "Phone"
                  FROM branch WHERE id = @branchId FOR UPDATE
                """, new { branchId }, tx) ?? throw DomainException.NotFound("Branch");
            // Managers keep their own branch's details; administrators any branch, and names
            var managesIt = await conn.ExecuteScalarAsync<bool>(
                """
                SELECT EXISTS (SELECT 1 FROM user_branch_role r JOIN app_role ar ON ar.code = r.role_code
                                WHERE r.user_id = @u AND r.branch_id = @b
                                  AND ('*' = ANY (ar.permissions) OR 'settings.edit' = ANY (ar.permissions)))
                """, new { u = ctx.UserId, b = (short)branchId }, tx);
            if (!ctx.Can("*") && !managesIt) throw DomainException.Forbidden("You can change only your own branch's details");
            if ((b.NameEn != nameEn || b.NameKn != nameKn) && !ctx.Can("*"))
                throw DomainException.Forbidden("Only an administrator can rename a branch");

            await conn.ExecuteAsync(
                "UPDATE branch SET name_en = @nameEn, name_kn = @nameKn, address_en = @addrEn, address_kn = @addrKn, pin_code = @pin, phone = @phone WHERE id = @branchId",
                new { nameEn, nameKn, addrEn, addrKn, pin, phone, branchId }, tx);
            var changes = new List<object>();
            void Diff(string field, string? from, string? to) { if (from != to) changes.Add(new { field, from, to }); }
            Diff("nameEn", b.NameEn, nameEn); Diff("nameKn", b.NameKn, nameKn); Diff("addressEn", b.AddressEn, addrEn);
            Diff("addressKn", b.AddressKn, addrKn); Diff("pinCode", b.PinCode, pin); Diff("phone", b.Phone, phone);
            if (changes.Count > 0)
                await Audit.WriteAsync(conn, tx, ctx, "SETTING_CHANGED", "branch", b.Code, new { section = "BRANCH", target = $"{b.NameEn} ({b.Code})", changes });
            return 0;
        });
        return await GetAsync(conn, ctx);
    }

    /// <summary>A new branch; every administrator gets the administrator role there so it can be set up.</summary>
    public static async Task<SanghaProfileDto> AddBranchAsync(NpgsqlConnection conn, RequestContext ctx, NewBranch req)
    {
        if (!ctx.Can("*")) throw DomainException.Forbidden("Only an administrator can add a branch");
        var errors = new List<string>();
        var code = (req.Code ?? "").Trim().ToUpperInvariant();
        if (!BranchCodeRx().IsMatch(code)) errors.Add("branch code must be 2 to 10 capital letters or digits");
        var nameEn = Text(req.NameEn, 3, 120, "branch name in English", errors);
        var nameKn = Text(req.NameKn, 2, 200, "branch name in Kannada", errors);
        var addrEn = Text(req.AddressEn, 0, 400, "address", errors);
        var addrKn = Text(req.AddressKn, 0, 600, "address in Kannada", errors);
        var pin = Pin(req.PinCode, errors);
        var phone = Phone(req.Phone, errors);
        if (errors.Count > 0) throw new DomainException("VALIDATION", string.Join("; ", errors));
        await conn.InTransactionAsync(async tx =>
        {
            if (await conn.ExecuteScalarAsync<bool>("SELECT EXISTS (SELECT 1 FROM branch WHERE code = @code)", new { code }, tx))
                throw DomainException.Conflict("BRANCH_EXISTS", "A branch with this code already exists");
            var id = await conn.ExecuteScalarAsync<short>(
                """
                INSERT INTO branch (code, name_en, name_kn, opened_on, address_en, address_kn, pin_code, phone)
                VALUES (@code, @nameEn, @nameKn, @openedOn, @addrEn, @addrKn, @pin, @phone) RETURNING id
                """, new { code, nameEn, nameKn, openedOn = req.OpenedOn ?? DateOnly.FromDateTime(DateTime.Today), addrEn, addrKn, pin, phone }, tx);
            await conn.ExecuteAsync(
                """
                INSERT INTO user_branch_role (user_id, branch_id, role_code)
                SELECT DISTINCT r.user_id, @id, 'ADMIN' FROM user_branch_role r JOIN app_user u ON u.id = r.user_id
                 WHERE r.role_code = 'ADMIN' AND u.status = 'ACTIVE'
                """, new { id }, tx);
            await Audit.WriteAsync(conn, tx, ctx, "BRANCH_ADDED", "branch", code, new { target = $"{nameEn} ({code})" });
            return 0;
        });
        return await GetAsync(conn, ctx);
    }

    public static async Task<(byte[] Bytes, string Mime)?> LogoAsync(NpgsqlConnection conn)
    {
        var row = await conn.QuerySingleAsync<(byte[]? Logo, string? Mime)>("SELECT logo, logo_mime FROM sangha_profile");
        return row.Logo is null ? null : (row.Logo, row.Mime!);
    }

    public static async Task<SanghaProfileDto> SetLogoAsync(NpgsqlConnection conn, RequestContext ctx, LogoInput? req)
    {
        ctx.Require("settings.edit");
        byte[]? bytes = null;
        if (req is not null)
        {
            try { bytes = Convert.FromBase64String(req.Base64 ?? ""); }
            catch (FormatException) { throw new DomainException("VALIDATION", "the logo could not be read"); }
            if (bytes.Length == 0 || bytes.Length > MaxLogoBytes) throw new DomainException("VALIDATION", "the logo must be under 300 KB");
            if (!Members.MemberService.LooksLike(bytes, req.ContentType)) throw new DomainException("VALIDATION", "the logo must be a PNG, JPG or WEBP image");
        }
        await conn.InTransactionAsync(async tx =>
        {
            await conn.ExecuteAsync("UPDATE sangha_profile SET logo = @bytes, logo_mime = @mime, updated_at = now()",
                new { bytes, mime = bytes is null ? null : req!.ContentType }, tx);
            await Audit.WriteAsync(conn, tx, ctx, "SETTING_CHANGED", "sangha_profile", "logo",
                new { section = "PROFILE", changes = new[] { new { field = "logo", from = (string?)null, to = bytes is null ? "removed" : "new logo" } } });
            return 0;
        });
        return await GetAsync(conn, ctx);
    }

    private static string? Text(string? s, int min, int max, string what, List<string> errors)
    {
        var v = Clean(s);
        if (v is null) { if (min > 0) errors.Add($"{what} is required"); return null; }
        if (v.Length < min || v.Length > max) errors.Add($"{what} must be {min} to {max} characters");
        return v;
    }

    private static string? Pin(string? s, List<string> errors)
    {
        var v = Clean(s);
        if (v is not null && !PinRx().IsMatch(v)) errors.Add("PIN code must be 6 digits");
        return v;
    }

    private static string? Phone(string? s, List<string> errors)
    {
        var v = Clean(s);
        if (v is null) return null;
        var digits = new string(v.Where(char.IsDigit).ToArray());
        if (!PhoneRx().IsMatch(v) || digits.Length is < 6 or > 13) errors.Add("phone number is invalid");
        return v;
    }

    private static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    [GeneratedRegex("^[1-9][0-9]{5}$")] private static partial Regex PinRx();
    [GeneratedRegex("^[A-Z0-9]{2,10}$")] private static partial Regex BranchCodeRx();
    [GeneratedRegex(@"^\+?[0-9][0-9 \-/,]{4,30}$")] private static partial Regex PhoneRx();
    [GeneratedRegex(@"^[^@\s]+@[^@\s]+\.[^@\s]+$")] private static partial Regex EmailRx();
    [GeneratedRegex("^[A-Z]{5}[0-9]{4}[A-Z]$")] private static partial Regex PanRx();
    [GeneratedRegex("^[A-Z]{4}[0-9]{5}[A-Z]$")] private static partial Regex TanRx();

    private sealed record Row(string Code, string NameEn, string NameKn, string RegisteredAct, string? RegistrationNo, DateOnly? RegisteredOn,
        string? AddressEn, string? AddressKn, string? PinCode, string? Phone, string? Email, string? Pan, string? Tan, bool HasLogo, long Version);
}

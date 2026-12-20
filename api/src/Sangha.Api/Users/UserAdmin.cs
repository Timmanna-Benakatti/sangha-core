using System.Security.Cryptography;
using Dapper;
using Npgsql;
using Sangha.Api.Infrastructure;
using Sangha.Core.Common;
using Sangha.Core.Data;
using Sangha.Core.Ledger;

namespace Sangha.Api.Users;

public sealed record UserRoleDto(long BranchId, string BranchCode, string BranchNameEn, string BranchNameKn, string Role);
public sealed record DrawerDto(long BranchId, string AccountNo, decimal Balance, string Status);
public sealed record UserDto(long Id, string Username, string FullName, string? Phone, string PreferredLang, string Status,
    string? StatusReason, bool MustChangePassword, int FailedLogins, DateTime? LastLoginAt, DateTime CreatedAt,
    IReadOnlyList<UserRoleDto> Roles, IReadOnlyList<DrawerDto> Drawers, bool Manageable);
public sealed record RoleOption(string Code, string NameEn, string NameKn, IReadOnlyList<string> Permissions);
public sealed record BranchOption(long Id, string Code, string NameEn, string NameKn);
public sealed record UserAdminOptions(IReadOnlyList<RoleOption> Roles, IReadOnlyList<BranchOption> Branches);

public sealed record RoleInput(long BranchId, string Role);
public sealed record CreateUser(string Username, string FullName, string? Phone, string? PreferredLang, IReadOnlyList<RoleInput>? Roles);
public sealed record UpdateUser(string FullName, string? Phone, string? PreferredLang, IReadOnlyList<RoleInput>? Roles);
public sealed record StatusInput(string? Reason);
public sealed record DrawerInput(long BranchId);
public sealed record UserWithPassword(UserDto User, string TemporaryPassword);

/// <summary>
/// Staff accounts, managed from the screen. Admins manage everyone; managers manage staff at the branches
/// where they are manager, and cannot create, change or grant the administrator role. Nobody changes their
/// own roles or status, and the last active administrator always stays.
/// </summary>
public static class UserAdmin
{
    private const string Admin = "ADMIN";

    public static async Task<IReadOnlyList<UserDto>> ListAsync(NpgsqlConnection conn, RequestContext ctx)
    {
        ctx.Require("user.manage");
        var scope = await ScopeAsync(conn, ctx);
        var users = (await conn.QueryAsync<UserRow>(
            """
            SELECT id AS "Id", username AS "Username", full_name AS "FullName", phone AS "Phone", preferred_lang AS "PreferredLang",
                   status AS "Status", status_reason AS "StatusReason", must_change_password AS "MustChangePassword",
                   failed_logins::int AS "FailedLogins", last_login_at AS "LastLoginAt", created_at AS "CreatedAt"
              FROM app_user WHERE username NOT LIKE 'system.%' ORDER BY (status = 'ACTIVE') DESC, full_name
            """)).ToList();
        var roles = (await conn.QueryAsync<(long UserId, long BranchId, string Code, string NameEn, string NameKn, string Role)>(
            """
            SELECT r.user_id, b.id::bigint, b.code, b.name_en, b.name_kn, r.role_code
              FROM user_branch_role r JOIN branch b ON b.id = r.branch_id ORDER BY b.is_head_office DESC, b.code
            """)).ToLookup(r => r.UserId);
        var drawers = (await conn.QueryAsync<(long UserId, long BranchId, string AccountNo, decimal Balance, string Status)>(
            """
            SELECT s.user_id, s.branch_id::bigint, s.account_no, coalesce(ab.balance, 0), s.status
              FROM sub_account s LEFT JOIN account_balance ab ON ab.sub_account_id = s.id
             WHERE s.owner_type = 'TELLER'
            """)).ToLookup(d => d.UserId);

        return users.Select(u =>
        {
            var userRoles = roles[u.Id].Select(r => new UserRoleDto(r.BranchId, r.Code, r.NameEn, r.NameKn, r.Role)).ToList();
            return new UserDto(u.Id, u.Username, u.FullName, u.Phone, u.PreferredLang, u.Status, u.StatusReason, u.MustChangePassword,
                u.FailedLogins, u.LastLoginAt, u.CreatedAt, userRoles,
                drawers[u.Id].Select(d => new DrawerDto(d.BranchId, d.AccountNo, d.Balance, d.Status)).ToList(),
                CanManage(ctx, scope, u.Id, userRoles));
        }).ToList();
    }

    public static async Task<UserAdminOptions> OptionsAsync(NpgsqlConnection conn, RequestContext ctx)
    {
        ctx.Require("user.manage");
        var scope = await ScopeAsync(conn, ctx);
        var roles = (await conn.QueryAsync<(string Code, string NameEn, string NameKn, string Perms)>(
            "SELECT code, name_en, name_kn, array_to_string(permissions, ',') FROM app_role ORDER BY CASE code WHEN 'ADMIN' THEN 1 WHEN 'MANAGER' THEN 2 WHEN 'CLERK' THEN 3 WHEN 'CASHIER' THEN 4 ELSE 5 END"))
            .Where(r => scope.IsAdmin || r.Code != Admin)
            .Select(r => new RoleOption(r.Code, r.NameEn, r.NameKn, r.Perms.Split(',', StringSplitOptions.RemoveEmptyEntries))).ToList();
        var branches = (await conn.QueryAsync<BranchOption>(
            "SELECT id::bigint AS \"Id\", code AS \"Code\", name_en AS \"NameEn\", name_kn AS \"NameKn\" FROM branch WHERE status = 'ACTIVE' ORDER BY is_head_office DESC, code"))
            .Where(b => scope.IsAdmin || scope.Branches.Contains(b.Id)).ToList();
        return new UserAdminOptions(roles, branches);
    }

    public static async Task<UserWithPassword> CreateAsync(NpgsqlConnection conn, RequestContext ctx, CreateUser req)
    {
        ctx.Require("user.manage");
        var scope = await ScopeAsync(conn, ctx);
        var username = (req.Username ?? "").Trim().ToLowerInvariant();
        var errors = new List<string>();
        if (!System.Text.RegularExpressions.Regex.IsMatch(username, "^[a-z0-9._-]{3,60}$"))
            errors.Add("username: 3 to 60 small letters, digits, dot, dash or underscore");
        CheckPerson(req.FullName, req.Phone, req.PreferredLang, errors);
        var roles = (req.Roles ?? []).ToList();
        if (roles.Count == 0) errors.Add("give the user a role at one branch at least");
        if (errors.Count > 0) throw new DomainException("VALIDATION", string.Join("; ", errors));
        await CheckRolesAsync(conn, scope, roles, current: []);

        var temp = TemporaryPassword();
        var id = await conn.InTransactionAsync(async tx =>
        {
            if (await conn.ExecuteScalarAsync<bool>("SELECT EXISTS (SELECT 1 FROM app_user WHERE username = @username)", new { username }, tx))
                throw DomainException.Conflict("USERNAME_TAKEN", "That username is already in use");
            var newId = await conn.ExecuteScalarAsync<long>(
                """
                INSERT INTO app_user (username, full_name, phone, password_hash, preferred_lang, must_change_password)
                VALUES (@username, @fullName, @phone, @hash, @lang, true) RETURNING id
                """, new { username, fullName = req.FullName.Trim(), phone = Clean(req.Phone), hash = Passwords.Hash(temp), lang = req.PreferredLang ?? "kn" }, tx);
            foreach (var r in roles)
                await conn.ExecuteAsync("INSERT INTO user_branch_role (user_id, branch_id, role_code) VALUES (@newId, @b, @r)",
                    new { newId, b = (short)r.BranchId, r = r.Role }, tx);
            await Audit.WriteAsync(conn, tx, ctx, "USER_CREATED", "user", newId.ToString(),
                new { target = $"{req.FullName.Trim()} ({username})", roles = string.Join(", ", roles.Select(r => r.Role)) });
            return newId;
        });
        return new UserWithPassword(await GetAsync(conn, ctx, id), temp);
    }

    public static async Task<UserDto> UpdateAsync(NpgsqlConnection conn, RequestContext ctx, long userId, UpdateUser req)
    {
        ctx.Require("user.manage");
        var scope = await ScopeAsync(conn, ctx);
        var target = await TargetAsync(conn, ctx, scope, userId, allowSelf: true);
        var errors = new List<string>();
        CheckPerson(req.FullName, req.Phone, req.PreferredLang, errors);
        if (errors.Count > 0) throw new DomainException("VALIDATION", string.Join("; ", errors));

        await conn.InTransactionAsync(async tx =>
        {
            var changes = new List<object>();
            var before = await conn.QuerySingleAsync<(string FullName, string? Phone, string Lang)>(
                "SELECT full_name, phone, preferred_lang FROM app_user WHERE id = @userId FOR UPDATE", new { userId }, tx);
            await conn.ExecuteAsync("UPDATE app_user SET full_name = @n, phone = @p, preferred_lang = @l, updated_at = now() WHERE id = @userId",
                new { n = req.FullName.Trim(), p = Clean(req.Phone), l = req.PreferredLang ?? before.Lang, userId }, tx);
            if (before.FullName != req.FullName.Trim()) changes.Add(new { field = "fullName", from = before.FullName, to = req.FullName.Trim() });
            if (before.Phone != Clean(req.Phone)) changes.Add(new { field = "phone", from = before.Phone, to = Clean(req.Phone) });

            if (req.Roles is { } wanted)
            {
                if (userId == ctx.UserId) throw DomainException.Conflict("OWN_ROLES", "You cannot change your own roles; ask another administrator");
                // Only the branches the caller looks after change; roles elsewhere stay as they are
                var current = target.Roles.Where(r => scope.IsAdmin || scope.Branches.Contains(r.BranchId)).ToList();
                await CheckRolesAsync(conn, scope, wanted.ToList(), current.Select(r => new RoleInput(r.BranchId, r.Role)).ToList());
                var after = wanted.Count + target.Roles.Count - current.Count;
                if (after == 0) throw new DomainException("VALIDATION", "a user needs a role at one branch at least; disable the user instead");
                if (current.Any(r => r.Role == Admin) && !wanted.Any(r => r.Role == Admin)) await EnsureAnotherAdminAsync(conn, tx, userId);
                foreach (var r in current)
                    await conn.ExecuteAsync("DELETE FROM user_branch_role WHERE user_id = @userId AND branch_id = @b", new { userId, b = (short)r.BranchId }, tx);
                foreach (var r in wanted)
                    await conn.ExecuteAsync("INSERT INTO user_branch_role (user_id, branch_id, role_code) VALUES (@userId, @b, @r)",
                        new { userId, b = (short)r.BranchId, r = r.Role }, tx);
                var from = string.Join(", ", current.Select(r => $"{r.Role} @ {r.BranchCode}"));
                var codes = (await conn.QueryAsync<(long Id, string Code)>("SELECT id::bigint, code FROM branch", transaction: tx)).ToDictionary(x => x.Id, x => x.Code);
                var to = string.Join(", ", wanted.Select(r => $"{r.Role} @ {codes.GetValueOrDefault(r.BranchId, "?")}"));
                if (from != to) changes.Add(new { field = "roles", from, to });
            }
            await Audit.WriteAsync(conn, tx, ctx, "USER_UPDATED", "user", userId.ToString(), new { target = Target(target), section = "USER", changes });
            return 0;
        });
        return await GetAsync(conn, ctx, userId);
    }

    public static async Task<UserWithPassword> ResetPasswordAsync(NpgsqlConnection conn, RequestContext ctx, long userId)
    {
        ctx.Require("user.manage");
        var scope = await ScopeAsync(conn, ctx);
        var target = await TargetAsync(conn, ctx, scope, userId, allowSelf: false);
        var temp = TemporaryPassword();
        await conn.InTransactionAsync(async tx =>
        {
            // A reset also unlocks: the usual reason for a reset is a forgotten password after too many tries
            await conn.ExecuteAsync(
                """
                UPDATE app_user SET password_hash = @hash, must_change_password = true, failed_logins = 0,
                       status = CASE WHEN status = 'LOCKED' THEN 'ACTIVE' ELSE status END, updated_at = now()
                 WHERE id = @userId
                """, new { hash = Passwords.Hash(temp), userId }, tx);
            await Audit.WriteAsync(conn, tx, ctx, "PASSWORD_RESET", "user", userId.ToString(), new { target = Target(target) });
            return 0;
        });
        return new UserWithPassword(await GetAsync(conn, ctx, userId), temp);
    }

    public static async Task<UserDto> SetStatusAsync(NpgsqlConnection conn, RequestContext ctx, long userId, string action, StatusInput req)
    {
        ctx.Require("user.manage");
        var scope = await ScopeAsync(conn, ctx);
        var target = await TargetAsync(conn, ctx, scope, userId, allowSelf: false);
        var reason = Clean(req.Reason);
        await conn.InTransactionAsync(async tx =>
        {
            switch (action)
            {
                case "lock":
                    if (target.Status != "ACTIVE") throw DomainException.Conflict("NOT_ACTIVE", "Only an active user can be locked");
                    await SetAsync("LOCKED");
                    break;
                case "unlock":
                    if (target.Status != "LOCKED") throw DomainException.Conflict("NOT_LOCKED", "This user is not locked");
                    await conn.ExecuteAsync("UPDATE app_user SET failed_logins = 0 WHERE id = @userId", new { userId }, tx);
                    await SetAsync("ACTIVE");
                    break;
                case "disable":
                    if (reason is null || reason.Length < 3) throw new DomainException("REASON_REQUIRED", "Give the reason, for example: left the sangha");
                    if (target.Roles.Any(r => r.Role == Admin)) await EnsureAnotherAdminAsync(conn, tx, userId);
                    var cash = await conn.ExecuteScalarAsync<decimal>(
                        """
                        SELECT coalesce(sum(ab.balance), 0) FROM sub_account s JOIN account_balance ab ON ab.sub_account_id = s.id
                         WHERE s.owner_type = 'TELLER' AND s.user_id = @userId
                        """, new { userId }, tx);
                    if (cash != 0)
                        throw DomainException.Conflict("DRAWER_NOT_EMPTY", $"This user's cash drawer still holds {cash:0.00}; hand the cash over before disabling");
                    await SetAsync("DISABLED");
                    await conn.ExecuteAsync("UPDATE sub_account SET status = 'FROZEN' WHERE owner_type = 'TELLER' AND user_id = @userId AND status = 'ACTIVE'", new { userId }, tx);
                    break;
                case "enable":
                    if (target.Status != "DISABLED") throw DomainException.Conflict("NOT_DISABLED", "This user is not disabled");
                    await SetAsync("ACTIVE");
                    await conn.ExecuteAsync("UPDATE sub_account SET status = 'ACTIVE' WHERE owner_type = 'TELLER' AND user_id = @userId AND status = 'FROZEN'", new { userId }, tx);
                    break;
                default:
                    throw DomainException.NotFound("Action");
            }
            await Audit.WriteAsync(conn, tx, ctx, "USER_" + action.ToUpperInvariant() + (action.EndsWith('e') ? "D" : "ED"), "user", userId.ToString(), new { target = Target(target), reason });
            return 0;

            Task SetAsync(string status) => conn.ExecuteAsync(
                "UPDATE app_user SET status = @status, status_reason = @reason, updated_at = now() WHERE id = @userId",
                new { status, reason, userId }, tx);
        });
        return await GetAsync(conn, ctx, userId);
    }

    /// <summary>Opens a cash drawer for the user at a branch, so they can take and pay cash there.</summary>
    public static async Task<UserDto> OpenDrawerAsync(NpgsqlConnection conn, RequestContext ctx, long userId, DrawerInput req)
    {
        ctx.Require("user.manage");
        var scope = await ScopeAsync(conn, ctx);
        var target = await TargetAsync(conn, ctx, scope, userId, allowSelf: true);
        if (!scope.IsAdmin && !scope.Branches.Contains(req.BranchId)) throw DomainException.Forbidden("You do not look after that branch");
        var role = target.Roles.FirstOrDefault(r => r.BranchId == req.BranchId)
                   ?? throw new DomainException("VALIDATION", "give the user a role at this branch first");
        var canPost = await conn.ExecuteScalarAsync<bool>(
            "SELECT 'txn.post' = ANY (permissions) OR 'txn.*' = ANY (permissions) OR '*' = ANY (permissions) FROM app_role WHERE code = @r", new { r = role.Role });
        if (!canPost) throw new DomainException("VALIDATION", $"the {role.Role.ToLowerInvariant()} role does not handle cash");
        await conn.InTransactionAsync(async tx =>
        {
            if (await conn.ExecuteScalarAsync<bool>(
                    "SELECT EXISTS (SELECT 1 FROM sub_account WHERE owner_type = 'TELLER' AND user_id = @userId AND branch_id = @b)",
                    new { userId, b = (short)req.BranchId }, tx))
                throw DomainException.Conflict("DRAWER_EXISTS", "This user already has a cash drawer at this branch");
            var day = await conn.ExecuteScalarAsync<DateOnly?>(
                "SELECT max(business_date) FROM business_day WHERE branch_id = @b", new { b = (short)req.BranchId }, tx) ?? DateOnly.FromDateTime(DateTime.Today);
            var accountNo = await conn.ExecuteScalarAsync<string>(
                """
                INSERT INTO sub_account (account_no, branch_id, owner_type, user_id, owner_name, control_gl_code, opened_on)
                VALUES (next_account_no('TL', @b), @b, 'TELLER', @userId, @name, '3102', @day) RETURNING account_no
                """, new { b = (short)req.BranchId, userId, name = target.FullName, day }, tx);
            await conn.ExecuteAsync(
                "INSERT INTO account_balance (sub_account_id) SELECT id FROM sub_account WHERE account_no = @accountNo ON CONFLICT DO NOTHING", new { accountNo }, tx);
            await Audit.WriteAsync(conn, tx, ctx, "DRAWER_OPENED", "user", userId.ToString(), new { target = Target(target), drawer = accountNo });
            return 0;
        });
        return await GetAsync(conn, ctx, userId);
    }

    // ------------------------------------------------------------------ helpers

    private sealed record Scope(bool IsAdmin, HashSet<long> Branches);

    /// <summary>Admins look after every branch; managers the branches where they hold user.manage.</summary>
    private static async Task<Scope> ScopeAsync(NpgsqlConnection conn, RequestContext ctx)
    {
        var rows = (await conn.QueryAsync<(long BranchId, string Role, string Perms)>(
            """
            SELECT r.branch_id::bigint, r.role_code, array_to_string(ar.permissions, ',')
              FROM user_branch_role r JOIN app_role ar ON ar.code = r.role_code WHERE r.user_id = @u
            """, new { u = ctx.UserId })).ToList();
        var isAdmin = rows.Any(r => r.Role == Admin);
        var branches = rows.Where(r => r.Perms.Split(',').Any(p => p is "*" or "user.*" or "user.manage")).Select(r => r.BranchId).ToHashSet();
        return new Scope(isAdmin, branches);
    }

    private static bool CanManage(RequestContext ctx, Scope scope, long userId, IReadOnlyList<UserRoleDto> roles) =>
        scope.IsAdmin || (roles.All(r => r.Role != Admin) && (roles.Count == 0 || roles.Any(r => scope.Branches.Contains(r.BranchId))));

    private static async Task<UserDto> TargetAsync(NpgsqlConnection conn, RequestContext ctx, Scope scope, long userId, bool allowSelf)
    {
        var target = await GetAsync(conn, ctx, userId);
        if (!allowSelf && userId == ctx.UserId) throw DomainException.Conflict("OWN_ACCOUNT", "You cannot do this to your own account; ask another administrator");
        if (!target.Manageable) throw DomainException.Forbidden("Only an administrator can change this user");
        return target;
    }

    private static async Task<UserDto> GetAsync(NpgsqlConnection conn, RequestContext ctx, long userId) =>
        (await ListAsync(conn, ctx)).FirstOrDefault(u => u.Id == userId) ?? throw DomainException.NotFound("User");

    private static async Task CheckRolesAsync(NpgsqlConnection conn, Scope scope, List<RoleInput> wanted, List<RoleInput> current)
    {
        var roles = (await conn.QueryAsync<string>("SELECT code FROM app_role")).ToHashSet();
        var branches = (await conn.QueryAsync<long>("SELECT id::bigint FROM branch WHERE status = 'ACTIVE'")).ToHashSet();
        foreach (var r in wanted)
        {
            if (!roles.Contains(r.Role)) throw new DomainException("VALIDATION", $"unknown role {r.Role}");
            if (!branches.Contains(r.BranchId)) throw new DomainException("VALIDATION", "unknown or closed branch");
            if (!scope.IsAdmin && !scope.Branches.Contains(r.BranchId)) throw DomainException.Forbidden("You do not look after that branch");
            if (!scope.IsAdmin && r.Role == Admin) throw DomainException.Forbidden("Only an administrator can give the administrator role");
        }
        if (wanted.GroupBy(r => r.BranchId).Any(g => g.Count() > 1)) throw new DomainException("VALIDATION", "one role per branch");
    }

    private static async Task EnsureAnotherAdminAsync(NpgsqlConnection conn, NpgsqlTransaction tx, long userId)
    {
        var others = await conn.ExecuteScalarAsync<int>(
            """
            SELECT count(DISTINCT u.id)::int FROM app_user u JOIN user_branch_role r ON r.user_id = u.id
             WHERE r.role_code = 'ADMIN' AND u.status = 'ACTIVE' AND u.id <> @userId
            """, new { userId }, tx);
        if (others == 0) throw DomainException.Conflict("LAST_ADMIN", "This is the only active administrator; add another one first");
    }

    private static void CheckPerson(string? fullName, string? phone, string? lang, List<string> errors)
    {
        if (string.IsNullOrWhiteSpace(fullName) || fullName.Trim().Length < 2) errors.Add("full name is required");
        if (!string.IsNullOrWhiteSpace(phone) && !System.Text.RegularExpressions.Regex.IsMatch(phone.Trim(), "^[6-9][0-9]{9}$")) errors.Add("mobile must be a 10-digit Indian number");
        if (lang is not (null or "kn" or "en")) errors.Add("language must be kn or en");
    }

    private static string Target(UserDto u) => $"{u.FullName} ({u.Username})";

    private static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    /// <summary>10 characters from letters and digits that cannot be mistaken for each other when read aloud or copied.</summary>
    private static string TemporaryPassword()
    {
        const string letters = "abcdefghjkmnpqrstuvwxyz", digits = "23456789";
        var chars = new char[10];
        for (var i = 0; i < chars.Length; i++)
        {
            var set = i is 3 or 7 ? digits : letters + digits;
            chars[i] = set[RandomNumberGenerator.GetInt32(set.Length)];
        }
        return new string(chars);
    }

    private sealed record UserRow(long Id, string Username, string FullName, string? Phone, string PreferredLang, string Status,
        string? StatusReason, bool MustChangePassword, int FailedLogins, DateTime? LastLoginAt, DateTime CreatedAt);
}

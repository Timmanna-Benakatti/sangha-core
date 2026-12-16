using Dapper;
using Npgsql;

namespace Sangha.Core.Platform;

public sealed record UserRow(long Id, string Username, string FullName, string PasswordHash, string PreferredLang, string Status, short FailedLogins, bool MustChangePassword);

public sealed record BranchAccess(short Id, string Code, string NameEn, string NameKn, string Role, string[] Permissions);

public sealed record SanghaProfile(string Code, string NameEn, string NameKn);

/// <summary>Users, their branch roles and login bookkeeping, inside a tenant database.</summary>
public static class IdentityStore
{
    public const int MaxFailedLogins = 5;

    public static Task<UserRow?> FindUserAsync(NpgsqlConnection conn, string username) =>
        conn.QuerySingleOrDefaultAsync<UserRow>(
            """
            SELECT id AS "Id", username AS "Username", full_name AS "FullName", password_hash AS "PasswordHash",
                   preferred_lang AS "PreferredLang", status AS "Status", failed_logins AS "FailedLogins",
                   must_change_password AS "MustChangePassword"
              FROM app_user WHERE username = @username
            """, new { username = username.Trim().ToLowerInvariant() });

    public static Task<UserRow?> GetUserAsync(NpgsqlConnection conn, long id) =>
        conn.QuerySingleOrDefaultAsync<UserRow>(
            """
            SELECT id AS "Id", username AS "Username", full_name AS "FullName", password_hash AS "PasswordHash",
                   preferred_lang AS "PreferredLang", status AS "Status", failed_logins AS "FailedLogins",
                   must_change_password AS "MustChangePassword"
              FROM app_user WHERE id = @id
            """, new { id });

    private sealed record BranchAccessRow(short Id, string Code, string NameEn, string NameKn, string Role, string Permissions);

    public static async Task<IReadOnlyList<BranchAccess>> BranchesAsync(NpgsqlConnection conn, long userId) =>
        (await conn.QueryAsync<BranchAccessRow>(
            """
            SELECT b.id AS "Id", b.code AS "Code", b.name_en AS "NameEn", b.name_kn AS "NameKn",
                   r.code AS "Role", array_to_string(r.permissions, ',') AS "Permissions"
              FROM user_branch_role ubr
              JOIN branch b   ON b.id = ubr.branch_id AND b.status = 'ACTIVE'
              JOIN app_role r ON r.code = ubr.role_code
             WHERE ubr.user_id = @userId
             ORDER BY b.is_head_office DESC, b.code
            """, new { userId }))
        .Select(r => new BranchAccess(r.Id, r.Code, r.NameEn, r.NameKn, r.Role, r.Permissions.Split(',', StringSplitOptions.RemoveEmptyEntries)))
        .ToList();

    public static Task<SanghaProfile> ProfileAsync(NpgsqlConnection conn) =>
        conn.QuerySingleAsync<SanghaProfile>(
            "SELECT code AS \"Code\", name_en AS \"NameEn\", name_kn AS \"NameKn\" FROM sangha_profile");

    /// <summary>Counts a wrong password; returns true when this one locked the account.</summary>
    public static async Task<bool> RecordFailedLoginAsync(NpgsqlConnection conn, long userId) =>
        await conn.ExecuteScalarAsync<string>(
            """
            UPDATE app_user SET failed_logins = failed_logins + 1,
                   status = CASE WHEN failed_logins + 1 >= @max THEN 'LOCKED' ELSE status END
             WHERE id = @userId
            RETURNING status
            """, new { userId, max = MaxFailedLogins }) == "LOCKED";

    public static Task RecordSuccessfulLoginAsync(NpgsqlConnection conn, long userId) =>
        conn.ExecuteAsync("UPDATE app_user SET failed_logins = 0, last_login_at = now() WHERE id = @userId", new { userId });

    public static Task SetPasswordHashAsync(NpgsqlConnection conn, long userId, string hash) =>
        conn.ExecuteAsync("UPDATE app_user SET password_hash = @hash, failed_logins = 0, status = CASE WHEN status = 'LOCKED' THEN 'ACTIVE' ELSE status END, must_change_password = false, password_changed_at = now() WHERE id = @userId",
            new { userId, hash });

    public static async Task<IReadOnlyList<(long Id, string Username)>> UsersWithoutPasswordAsync(NpgsqlConnection conn) =>
        (await conn.QueryAsync<(long, string)>("SELECT id, username FROM app_user WHERE password_hash = '!unset'")).ToList();
}

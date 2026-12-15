using Dapper;
using Npgsql;
using Sangha.Core.Common;
using Sangha.Core.Ledger;

namespace Sangha.Core.Settings;

/// <summary>A charge collected at admission besides shares (admission fee, Kalyan fund, building fund, miscellaneous). Never refunded.</summary>
public sealed record AdmissionCharge(string Code, string NameEn, string NameKn, string GlCode, decimal Amount,
    bool Mandatory, bool DefaultOn, bool IsActive);

public sealed record UpdateAdmissionCharge(decimal Amount, bool IsActive, bool DefaultOn);

public static class AdmissionCharges
{
    private const string Select =
        """
        SELECT code AS "Code", name_en AS "NameEn", name_kn AS "NameKn", gl_code AS "GlCode", amount AS "Amount",
               mandatory AS "Mandatory", default_on AS "DefaultOn", is_active AS "IsActive"
          FROM admission_charge
        """;

    public static async Task<IReadOnlyList<AdmissionCharge>> ListAsync(NpgsqlConnection conn, RequestContext ctx)
    {
        ctx.Require("member.view");
        return (await conn.QueryAsync<AdmissionCharge>(Select + " ORDER BY sort, code")).ToList();
    }

    public static async Task<AdmissionCharge> UpdateAsync(NpgsqlConnection conn, RequestContext ctx, string code, UpdateAdmissionCharge req)
    {
        ctx.Require("settings.edit");
        if (req.Amount < 0 || decimal.Round(req.Amount, 2) != req.Amount || req.Amount > 1_000_000)
            throw new DomainException("VALIDATION", "amount is invalid");
        if (req.IsActive && req.Amount <= 0) throw new DomainException("VALIDATION", "a charge in use needs an amount above zero");

        await using var tx = await conn.BeginTransactionAsync();
        var before = await conn.QuerySingleOrDefaultAsync<AdmissionCharge>(Select + " WHERE code = @code FOR UPDATE", new { code }, tx)
                     ?? throw DomainException.NotFound("Admission charge");
        if (before.Mandatory && !req.IsActive) throw new DomainException("VALIDATION", "the admission fee is always collected");
        await conn.ExecuteAsync(
            """
            UPDATE admission_charge SET amount = @Amount, is_active = @IsActive, default_on = @defaultOn,
                   updated_by = @userId, updated_at = now()
             WHERE code = @code
            """, new { req.Amount, req.IsActive, defaultOn = before.Mandatory || req.DefaultOn, userId = ctx.UserId, code }, tx);
        await Audit.WriteAsync(conn, tx, ctx, "SETTING_CHANGED", "admission_charge", code,
            new { before = new { before.Amount, before.IsActive, before.DefaultOn }, after = req });
        await tx.CommitAsync();
        return await conn.QuerySingleAsync<AdmissionCharge>(Select + " WHERE code = @code", new { code });
    }

    /// <summary>The charges for one admission: every active mandatory charge, plus the optional ones the clerk ticked.</summary>
    public static async Task<IReadOnlyList<AdmissionCharge>> ForAdmissionAsync(NpgsqlConnection conn, NpgsqlTransaction tx, IReadOnlyList<string>? optional)
    {
        var all = (await conn.QueryAsync<AdmissionCharge>(Select + " WHERE is_active ORDER BY sort, code", transaction: tx)).ToList();
        var chosen = (optional ?? []).Select(c => c.Trim().ToUpperInvariant()).Distinct().ToList();
        var unknown = chosen.Where(c => !all.Any(a => a.Code == c && !a.Mandatory)).ToList();
        if (unknown.Count > 0) throw new DomainException("VALIDATION", $"charge not available: {string.Join(", ", unknown)}");
        return all.Where(a => a.Mandatory || chosen.Contains(a.Code)).ToList();
    }
}

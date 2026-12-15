using Dapper;
using Npgsql;
using Sangha.Core.Common;
using Sangha.Core.Ledger;

namespace Sangha.Core.Members;

// Editing a member after admission, one section at a time. Each request carries the member's
// version as read; if someone else saved in between, the edit is refused (409 STALE_MEMBER).

public sealed record EditPersonal(int Version,
    string NameEn, string? NameKn, string? FatherOrSpouse, string? MotherName, string? Gender, DateOnly? DateOfBirth,
    string? MaritalStatus, string? Occupation, decimal? MonthlyIncome, string? Phone, string? Whatsapp, string? Email,
    string? OldAccountNo, string? AadhaarLast4, string? Pan, string? VoterId, string? ReferrerMemberNo);

public sealed record EditAddresses(int Version, AddressInput? Current, bool PermanentSameAsCurrent, AddressInput? Permanent);
public sealed record EditFamily(int Version, IReadOnlyList<FamilyInput>? Family);
public sealed record EditReferences(int Version, IReadOnlyList<ReferenceInput>? References);
/// <summary>Bank null removes it. A blank account number keeps the saved one (the screen only ever sees XXXX1234).</summary>
public sealed record EditBank(int Version, BankInput? Bank);

public sealed record FieldChange(string Field, string? From, string? To);

public static partial class MemberService
{
    public static async Task<MemberDetail> EditPersonalAsync(NpgsqlConnection conn, RequestContext ctx, long memberId, EditPersonal req)
    {
        ctx.Require("member.edit");
        return await EditAsync(conn, ctx, memberId, req.Version, "PERSONAL", async (tx, joinedOn) =>
        {
            var errors = new List<string>();
            CheckPerson(new PersonFields(req.NameEn, req.FatherOrSpouse, req.Gender, req.DateOfBirth, req.Phone, req.Whatsapp,
                req.Email, req.MaritalStatus, req.MonthlyIncome, req.AadhaarLast4, req.Pan), joinedOn, errors);
            if (errors.Count > 0) throw new DomainException("VALIDATION", string.Join("; ", errors.Distinct()));

            var referrerId = await MemberIdAsync(conn, tx, req.ReferrerMemberNo, "Referrer");
            if (referrerId == memberId) throw new DomainException("VALIDATION", "a member cannot refer themselves");

            var before = await conn.QuerySingleAsync<PersonalSnapshot>(PersonalSelect, new { memberId }, tx);
            var after = new PersonalSnapshot(req.NameEn.Trim(), Clean(req.NameKn), Clean(req.FatherOrSpouse), Clean(req.MotherName),
                Clean(req.Gender), req.DateOfBirth, Clean(req.MaritalStatus), Clean(req.Occupation), req.MonthlyIncome,
                Clean(req.Phone), Clean(req.Whatsapp), Clean(req.Email)?.ToLowerInvariant(), Clean(req.OldAccountNo),
                Clean(req.AadhaarLast4), Clean(req.Pan)?.ToUpperInvariant(), Clean(req.VoterId)?.ToUpperInvariant(),
                Clean(req.ReferrerMemberNo)?.ToUpperInvariant());

            await conn.ExecuteAsync(
                """
                UPDATE member SET name_en = @NameEn, name_kn = @NameKn, father_or_spouse = @FatherOrSpouse, mother_name = @MotherName,
                       gender = @Gender, date_of_birth = @DateOfBirth, marital_status = @MaritalStatus, occupation = @Occupation,
                       monthly_income = @MonthlyIncome, phone = @Phone, whatsapp = @Whatsapp, email = @Email,
                       old_account_no = @OldAccountNo, aadhaar_last4 = @AadhaarLast4, pan = @Pan, voter_id = @VoterId,
                       referrer_member_id = @referrerId
                 WHERE id = @memberId
                """,
                new
                {
                    after.NameEn, after.NameKn, after.FatherOrSpouse, after.MotherName, after.Gender, after.DateOfBirth,
                    after.MaritalStatus, after.Occupation, after.MonthlyIncome, after.Phone, after.Whatsapp, after.Email,
                    after.OldAccountNo, after.AadhaarLast4, after.Pan, after.VoterId, referrerId, memberId
                }, tx);

            // Account names follow the member's name, so passbooks and the counter show the corrected name
            if (before.NameEn != after.NameEn)
                await conn.ExecuteAsync("UPDATE sub_account SET owner_name = @n WHERE member_id = @memberId", new { n = after.NameEn, memberId }, tx);

            return Diff(before, after);
        });
    }

    public static Task<MemberDetail> EditAddressesAsync(NpgsqlConnection conn, RequestContext ctx, long memberId, EditAddresses req)
    {
        ctx.Require("member.edit");
        return EditAsync(conn, ctx, memberId, req.Version, "ADDRESS", async (tx, _) =>
        {
            var errors = new List<string>();
            CheckAddresses(req.Current, req.PermanentSameAsCurrent, req.Permanent, errors);
            if (errors.Count > 0) throw new DomainException("VALIDATION", string.Join("; ", errors.Distinct()));
            var before = await conn.ExecuteScalarAsync<string?>("SELECT address_en FROM member WHERE id = @memberId", new { memberId }, tx);
            await conn.ExecuteAsync("DELETE FROM member_address WHERE member_id = @memberId", new { memberId }, tx);
            await InsertAddressesAsync(conn, tx, memberId, req.Current, req.PermanentSameAsCurrent, req.Permanent);
            var after = FormatAddress(req.Current);
            await conn.ExecuteAsync("UPDATE member SET address_en = @after WHERE id = @memberId", new { after, memberId }, tx);
            return before == after ? [new FieldChange("permanentAddress", null, null)] : [new FieldChange("currentAddress", before, after)];
        });
    }

    public static Task<MemberDetail> EditFamilyAsync(NpgsqlConnection conn, RequestContext ctx, long memberId, EditFamily req)
    {
        ctx.Require("member.edit");
        return EditAsync(conn, ctx, memberId, req.Version, "FAMILY", async (tx, _) =>
        {
            var family = req.Family ?? [];
            var errors = new List<string>();
            CheckFamily(family, errors);
            if (errors.Count > 0) throw new DomainException("VALIDATION", string.Join("; ", errors.Distinct()));
            var before = await NomineeTextAsync(conn, tx, memberId);
            await conn.ExecuteAsync("DELETE FROM member_family WHERE member_id = @memberId", new { memberId }, tx);
            await InsertFamilyAsync(conn, tx, memberId, family);
            var after = await NomineeTextAsync(conn, tx, memberId);
            return [new FieldChange("family", $"{before.Count} people", $"{family.Count} people"),
                    .. before.Nominees == after.Nominees ? Array.Empty<FieldChange>() : [new FieldChange("nominees", before.Nominees, after.Nominees)]];
        });
    }

    public static Task<MemberDetail> EditReferencesAsync(NpgsqlConnection conn, RequestContext ctx, long memberId, EditReferences req)
    {
        ctx.Require("member.edit");
        return EditAsync(conn, ctx, memberId, req.Version, "REFERENCES", async (tx, _) =>
        {
            var references = req.References ?? [];
            var errors = new List<string>();
            CheckReferences(references, errors);
            if (errors.Count > 0) throw new DomainException("VALIDATION", string.Join("; ", errors.Distinct()));
            var before = await conn.ExecuteScalarAsync<int>("SELECT count(*) FROM member_reference WHERE member_id = @memberId", new { memberId }, tx);
            await conn.ExecuteAsync("DELETE FROM member_reference WHERE member_id = @memberId", new { memberId }, tx);
            await InsertReferencesAsync(conn, tx, memberId, references);
            return [new FieldChange("references", before.ToString(), references.Count.ToString())];
        });
    }

    public static Task<MemberDetail> EditBankAsync(NpgsqlConnection conn, RequestContext ctx, long memberId, EditBank req)
    {
        ctx.Require("member.edit");
        return EditAsync(conn, ctx, memberId, req.Version, "BANK", async (tx, _) =>
        {
            var saved = await conn.QuerySingleOrDefaultAsync<(string BankName, string AccountNo, string Ifsc)?>(
                "SELECT bank_name, account_no, ifsc::text FROM member_bank WHERE member_id = @memberId", new { memberId }, tx);
            string? Show((string BankName, string AccountNo, string Ifsc)? b) => b is { } x ? $"{x.BankName}, XXXX{x.AccountNo[^4..]}, {x.Ifsc}" : null;

            if (req.Bank is null)
            {
                await conn.ExecuteAsync("DELETE FROM member_bank WHERE member_id = @memberId", new { memberId }, tx);
                return [new FieldChange("bank", Show(saved), null)];
            }
            var bank = req.Bank;
            var errors = new List<string>();
            CheckBank(bank, requireAccountNo: saved is null, errors);
            if (errors.Count > 0) throw new DomainException("VALIDATION", string.Join("; ", errors.Distinct()));
            if (string.IsNullOrWhiteSpace(bank.AccountNo)) bank = bank with { AccountNo = saved!.Value.AccountNo };
            await UpsertBankAsync(conn, tx, memberId, bank);
            return [new FieldChange("bank", Show(saved), Show((bank.BankName.Trim(), bank.AccountNo.Trim(), bank.Ifsc.Trim().ToUpperInvariant())))];
        });
    }

    /// <summary>Locks the member, checks the version, runs the change, bumps the version and writes one audit row.</summary>
    private static async Task<MemberDetail> EditAsync(NpgsqlConnection conn, RequestContext ctx, long memberId, int version, string section,
        Func<NpgsqlTransaction, DateOnly, Task<IReadOnlyList<FieldChange>>> change)
    {
        await using (var tx = await conn.BeginTransactionAsync())
        {
            var row = await conn.QuerySingleOrDefaultAsync<(int Version, DateOnly JoinedOn, string Status)?>(
                "SELECT version, joined_on, status FROM member WHERE id = @memberId FOR UPDATE", new { memberId }, tx)
                ?? throw new DomainException("MEMBER_NOT_FOUND", "Member not found", 404);
            if (row.Version != version)
                throw DomainException.Conflict("STALE_MEMBER", "Someone else changed this member after you opened it. Reload and try again.");
            if (row.Status == "CLOSED") throw DomainException.Conflict("MEMBER_CLOSED", "This member is closed and cannot be changed");

            var changes = await change(tx, row.JoinedOn);
            await conn.ExecuteAsync("UPDATE member SET version = version + 1, updated_at = now(), updated_by = @userId WHERE id = @memberId",
                new { userId = ctx.UserId, memberId }, tx);
            await Audit.WriteAsync(conn, tx, ctx, "MEMBER_UPDATED", "member", memberId.ToString(), new { section, changes });
            await tx.CommitAsync();
        }
        return await GetAsync(conn, ctx, memberId);
    }

    private sealed record PersonalSnapshot(string NameEn, string? NameKn, string? FatherOrSpouse, string? MotherName, string? Gender,
        DateOnly? DateOfBirth, string? MaritalStatus, string? Occupation, decimal? MonthlyIncome, string? Phone, string? Whatsapp,
        string? Email, string? OldAccountNo, string? AadhaarLast4, string? Pan, string? VoterId, string? ReferrerMemberNo);

    private const string PersonalSelect =
        """
        SELECT m.name_en AS "NameEn", m.name_kn AS "NameKn", m.father_or_spouse AS "FatherOrSpouse", m.mother_name AS "MotherName",
               m.gender::text AS "Gender", m.date_of_birth AS "DateOfBirth", m.marital_status AS "MaritalStatus",
               m.occupation AS "Occupation", m.monthly_income AS "MonthlyIncome", m.phone AS "Phone", m.whatsapp AS "Whatsapp",
               m.email AS "Email", m.old_account_no AS "OldAccountNo", m.aadhaar_last4::text AS "AadhaarLast4", m.pan::text AS "Pan",
               m.voter_id AS "VoterId", r.member_no AS "ReferrerMemberNo"
          FROM member m LEFT JOIN member r ON r.id = m.referrer_member_id
         WHERE m.id = @memberId
        """;

    /// <summary>Field-by-field differences, for the activity log ("Mobile: 98450… → 98451…").</summary>
    private static IReadOnlyList<FieldChange> Diff(PersonalSnapshot a, PersonalSnapshot b)
    {
        static string? S(object? v) => v switch { null => null, DateOnly d => d.ToString("yyyy-MM-dd"), decimal m => m.ToString("0.00"), _ => v.ToString() };
        var changes = new List<FieldChange>();
        foreach (var p in typeof(PersonalSnapshot).GetProperties())
        {
            var (x, y) = (S(p.GetValue(a)), S(p.GetValue(b)));
            if (x != y) changes.Add(new FieldChange(char.ToLowerInvariant(p.Name[0]) + p.Name[1..], x, y));
        }
        return changes;
    }

    private static async Task<(int Count, string Nominees)> NomineeTextAsync(NpgsqlConnection conn, NpgsqlTransaction tx, long memberId)
    {
        var rows = (await conn.QueryAsync<(string Name, bool IsNominee, decimal? Percent)>(
            "SELECT name, is_nominee, nominee_percent FROM member_family WHERE member_id = @memberId ORDER BY seq", new { memberId }, tx)).ToList();
        return (rows.Count, string.Join(", ", rows.Where(r => r.IsNominee).Select(r => $"{r.Name} {r.Percent:0.##}%")));
    }
}

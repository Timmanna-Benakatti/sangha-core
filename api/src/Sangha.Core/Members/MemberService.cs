using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Dapper;
using Npgsql;
using Sangha.Core.Accounts;
using Sangha.Core.Common;
using Sangha.Core.Data;
using Sangha.Core.Ledger;

namespace Sangha.Core.Members;

/// <summary>A search hit. MatchedOn says why it matched when it was not by name or member number (AADHAAR, PHONE, ACCOUNT, FATHER, OLD_NO, VILLAGE).</summary>
public sealed record MemberSummary(long Id, string MemberNo, string NameEn, string? NameKn, string? Phone, string Status,
    string? FatherOrSpouse, string? Village, string? AadhaarLast4, string? MatchedOn, string? SavingsAccountNo = null);

public sealed record MemberDetail(long Id, string MemberNo, string NameEn, string? NameKn, string? Phone, string Status,
    string? FatherOrSpouse, string? MotherName, string? Gender, DateOnly? DateOfBirth, string? MaritalStatus,
    string? Occupation, decimal? MonthlyIncome, string? Whatsapp, string? Email, string? AddressEn, string? AddressKn,
    string? AadhaarLast4, string? Pan, string? VoterId, string? OldAccountNo, string? ReferrerMemberNo,
    DateOnly JoinedOn, string HomeBranchCode,
    IReadOnlyList<AddressDto> Addresses, IReadOnlyList<FamilyDto> Family, IReadOnlyList<ReferenceDto> References,
    BankDto? Bank, IReadOnlyList<string> Documents, int ProfilePercent, IReadOnlyList<AccountDto> Accounts,
    string HomeBranchNameEn, string HomeBranchNameKn, string? AdmittedBy, string? ReferrerName, int Version, long? AdmissionVoucherId,
    DateOnly? ClosedOn, string? ClosureReason);

public sealed record PagedResult<T>(IReadOnlyList<T> Items, int Total);

public static partial class MemberService
{
    /// <summary>
    /// Search as you type: part of the name (English or Kannada) or the father's or spouse's name, the member or
    /// account number, the mobile number, the old number, the village, or the last four digits of Aadhaar.
    /// Exact numbers first, then names that start with the text, then the rest; active members before others.
    /// </summary>
    public static async Task<PagedResult<MemberSummary>> SearchAsync(NpgsqlConnection conn, RequestContext ctx, string? q, int page, int pageSize)
    {
        ctx.Require("member.view");
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 100);
        var term = (q ?? "").Trim();
        var digits = term.Length > 0 && term.All(char.IsAsciiDigit);
        const string where =
            """
             WHERE (@term = ''
                OR m.member_no ILIKE @prefix OR (@digits AND m.member_no ~ @numRe)
                OR m.name_en ILIKE @contains
                OR m.name_kn ILIKE @contains
                OR m.father_or_spouse ILIKE @contains
                OR (@digits AND m.phone LIKE @contains)
                OR (@digits AND length(@term) = 4 AND m.aadhaar_last4 = @term)
                OR m.old_account_no = @term
                OR v.village ILIKE @prefix
                OR EXISTS (SELECT 1 FROM sub_account s WHERE s.member_id = m.id AND (s.account_no ILIKE @prefix OR (@digits AND s.account_no ~ @numRe))))
            """;
        const string from =
            """
              FROM member m
              LEFT JOIN LATERAL (SELECT a.village_city AS village FROM member_address a WHERE a.member_id = m.id AND a.kind = 'CURRENT' LIMIT 1) v ON true
            """;
        var args = new
        {
            term, digits, prefix = term + "%", numRe = "-0*" + (digits ? term.TrimStart('0') : "x") + "$",
            contains = "%" + term + "%", wordStart = "% " + term + "%", offset = (page - 1) * pageSize, pageSize,
        };
        var total = await conn.ExecuteScalarAsync<int>("SELECT count(*)" + from + where, args);
        var items = (await conn.QueryAsync<MemberSummary>(
            """
            SELECT m.id AS "Id", m.member_no AS "MemberNo", m.name_en AS "NameEn", m.name_kn AS "NameKn",
                   m.phone AS "Phone", m.status AS "Status", m.father_or_spouse AS "FatherOrSpouse", v.village AS "Village",
                   m.aadhaar_last4 AS "AadhaarLast4",
                   CASE WHEN @term = '' THEN NULL
                        WHEN m.name_en ILIKE @contains OR m.name_kn ILIKE @contains OR m.member_no ILIKE @prefix OR (@digits AND m.member_no ~ @numRe) THEN NULL
                        WHEN @digits AND length(@term) = 4 AND m.aadhaar_last4 = @term THEN 'AADHAAR'
                        WHEN @digits AND m.phone LIKE @contains THEN 'PHONE'
                        WHEN m.old_account_no = @term THEN 'OLD_NO'
                        WHEN m.father_or_spouse ILIKE @contains THEN 'FATHER'
                        WHEN v.village ILIKE @prefix THEN 'VILLAGE'
                        ELSE 'ACCOUNT' END AS "MatchedOn",
                   (SELECT s.account_no FROM sub_account s JOIN product p ON p.id = s.product_id
                     WHERE s.member_id = m.id AND p.kind = 'SAVINGS' AND s.status <> 'CLOSED' ORDER BY s.id LIMIT 1) AS "SavingsAccountNo"
            """ + from + where +
            """
             ORDER BY CASE WHEN @term = '' THEN 0
                           WHEN m.phone = @term OR m.aadhaar_last4 = @term OR upper(m.member_no) = upper(@term) OR m.old_account_no = @term OR (@digits AND m.member_no ~ @numRe) THEN 0
                           WHEN m.name_en ILIKE @prefix OR m.name_kn ILIKE @prefix THEN 1
                           WHEN m.name_en ILIKE @wordStart OR m.name_kn ILIKE @wordStart THEN 2
                           ELSE 3 END,
                      (m.status = 'ACTIVE') DESC,
                      CASE WHEN @term = '' THEN NULL ELSE m.name_en END, m.id DESC
             OFFSET @offset LIMIT @pageSize
            """, args)).ToList();
        return new PagedResult<MemberSummary>(items, total);
    }

    public static async Task<MemberDetail> GetAsync(NpgsqlConnection conn, RequestContext ctx, long memberId)
    {
        ctx.Require("member.view");
        var m = await conn.QuerySingleOrDefaultAsync<MemberRow>(
            """
            SELECT m.id AS "Id", m.member_no AS "MemberNo", m.name_en AS "NameEn", m.name_kn AS "NameKn",
                   m.phone AS "Phone", m.status AS "Status", m.father_or_spouse AS "FatherOrSpouse",
                   m.mother_name AS "MotherName", m.gender::text AS "Gender", m.date_of_birth AS "DateOfBirth",
                   m.marital_status AS "MaritalStatus", m.occupation AS "Occupation", m.monthly_income AS "MonthlyIncome",
                   m.whatsapp AS "Whatsapp", m.email AS "Email", m.address_en AS "AddressEn", m.address_kn AS "AddressKn",
                   m.aadhaar_last4::text AS "AadhaarLast4", m.pan::text AS "Pan", m.voter_id AS "VoterId",
                   m.old_account_no AS "OldAccountNo", r.member_no AS "ReferrerMemberNo",
                   m.joined_on AS "JoinedOn", b.code AS "HomeBranchCode",
                   b.name_en AS "HomeBranchNameEn", b.name_kn AS "HomeBranchNameKn", r.name_en AS "ReferrerName", m.version AS "Version",
                   m.closed_on AS "ClosedOn", m.closure_reason AS "ClosureReason",
                   (SELECT min(v.id) FROM voucher v JOIN voucher_line vl ON vl.voucher_id = v.id JOIN sub_account s ON s.id = vl.sub_account_id
                     WHERE s.member_id = m.id AND v.event_code = 'MEMBER_ADMISSION') AS "AdmissionVoucherId",
                   (SELECT coalesce(u.full_name, u.username) FROM audit_log a JOIN app_user u ON u.id = a.user_id
                     WHERE a.action = 'MEMBER_ADMITTED' AND a.entity = 'member' AND a.entity_id = m.id::text
                     ORDER BY a.id LIMIT 1) AS "AdmittedBy"
              FROM member m
              JOIN branch b      ON b.id = m.home_branch_id
              LEFT JOIN member r ON r.id = m.referrer_member_id
             WHERE m.id = @memberId
            """, new { memberId }) ?? throw DomainException.NotFound("Member");

        var addresses = (await conn.QueryAsync<AddressDto>(
            """
            SELECT kind AS "Kind", same_as_current AS "SameAsCurrent", line AS "Line", village_city AS "VillageCity",
                   taluk AS "Taluk", district AS "District", state AS "State", pin::text AS "Pin", landmark AS "Landmark",
                   residence_type AS "ResidenceType"
              FROM member_address WHERE member_id = @memberId ORDER BY kind
            """, new { memberId })).ToList();
        var family = (await conn.QueryAsync<FamilyDto>(
            """
            SELECT f.seq AS "Seq", f.name AS "Name", f.relationship AS "Relationship", f.age AS "Age", f.phone AS "Phone",
                   f.is_dependent AS "IsDependent", f.is_nominee AS "IsNominee", f.nominee_percent AS "NomineePercent",
                   l.member_no AS "LinkedMemberNo"
              FROM member_family f LEFT JOIN member l ON l.id = f.linked_member_id
             WHERE f.member_id = @memberId ORDER BY f.seq
            """, new { memberId })).ToList();
        var references = (await conn.QueryAsync<ReferenceDto>(
            """
            SELECT r.seq AS "Seq", r.name AS "Name", r.phone AS "Phone", r.relationship AS "Relationship", l.member_no AS "LinkedMemberNo"
              FROM member_reference r LEFT JOIN member l ON l.id = r.linked_member_id
             WHERE r.member_id = @memberId ORDER BY r.seq
            """, new { memberId })).ToList();
        var bank = await conn.QuerySingleOrDefaultAsync<BankDto>(
            """
            SELECT bank_name AS "BankName", holder_name AS "HolderName",
                   'XXXX' || right(account_no, 4) AS "AccountNoMasked", ifsc::text AS "Ifsc"
              FROM member_bank WHERE member_id = @memberId
            """, new { memberId });
        var documents = (await conn.QueryAsync<string>(
            "SELECT kind FROM member_document WHERE member_id = @memberId ORDER BY kind", new { memberId })).ToList();
        var accounts = await AccountService.ForMemberAsync(conn, memberId);

        // Profile completeness: the optional parts staff can fill in after admission
        var checks = new[]
        {
            m.NameKn is not null, m.MotherName is not null, m.MaritalStatus is not null, m.Occupation is not null,
            addresses.Any(a => a.Kind == "CURRENT"), addresses.Any(a => a.Kind == "PERMANENT"),
            family.Any(f => f.IsNominee), documents.Contains("PHOTO"), documents.Contains("SIGNATURE"),
            documents.Contains("AADHAAR"), m.Pan is not null || m.VoterId is not null,
            references.Count > 0, bank is not null
        };
        var percent = (int)Math.Round(100.0 * checks.Count(c => c) / checks.Length);

        return new MemberDetail(m.Id, m.MemberNo, m.NameEn, m.NameKn, m.Phone, m.Status, m.FatherOrSpouse, m.MotherName,
            m.Gender, m.DateOfBirth, m.MaritalStatus, m.Occupation, m.MonthlyIncome, m.Whatsapp, m.Email, m.AddressEn,
            m.AddressKn, m.AadhaarLast4, m.Pan, m.VoterId, m.OldAccountNo, m.ReferrerMemberNo, m.JoinedOn, m.HomeBranchCode,
            addresses, family, references, bank, documents, percent, accounts,
            m.HomeBranchNameEn, m.HomeBranchNameKn, m.AdmittedBy, m.ReferrerName, m.Version, m.AdmissionVoucherId, m.ClosedOn, m.ClosureReason);
    }

    /// <summary>Members who may be the same person: same mobile, same date of birth and Aadhaar last 4, or same name and date of birth.</summary>
    public static async Task<IReadOnlyList<DuplicateMatch>> DuplicatesAsync(NpgsqlConnection conn, RequestContext ctx,
        string? phone, DateOnly? dateOfBirth, string? aadhaarLast4, string? name)
    {
        ctx.Require("member.view");
        phone = Clean(phone);
        aadhaarLast4 = Clean(aadhaarLast4);
        name = Clean(name);
        if (phone is null && dateOfBirth is null) return [];
        return (await conn.QueryAsync<DuplicateMatch>(
            """
            SELECT id AS "Id", member_no AS "MemberNo", name_en AS "NameEn", phone AS "Phone", date_of_birth AS "DateOfBirth",
                   CASE WHEN @phone::text IS NOT NULL AND phone = @phone::text THEN 'PHONE'
                        WHEN @aadhaarLast4::text IS NOT NULL AND aadhaar_last4 = @aadhaarLast4::text THEN 'DOB_AADHAAR'
                        ELSE 'NAME_DOB' END AS "Reason"
              FROM member
             WHERE status <> 'CLOSED'
               AND ((@phone::text IS NOT NULL AND phone = @phone::text)
                 OR (@dob::date IS NOT NULL AND date_of_birth = @dob::date AND (
                        (@aadhaarLast4::text IS NOT NULL AND aadhaar_last4 = @aadhaarLast4::text)
                     OR (@name::text IS NOT NULL AND lower(name_en) = lower(@name::text)))))
             ORDER BY id
             LIMIT 10
            """, new { phone, dob = dateOfBirth, aadhaarLast4, name })).ToList();
    }

    public static async Task<(byte[] Content, string ContentType)> DocumentAsync(NpgsqlConnection conn, RequestContext ctx, long memberId, string kind)
    {
        ctx.Require("member.view");
        var doc = await conn.QuerySingleOrDefaultAsync<(byte[] Content, string ContentType)>(
            "SELECT content, content_type FROM member_document WHERE member_id = @memberId AND kind = @kind",
            new { memberId, kind = kind.ToUpperInvariant() });
        return doc.Content is null ? throw DomainException.NotFound("Document") : doc;
    }

    /// <summary>
    /// Admission in one step: the full profile, a share account, a savings account (optional) and one
    /// cash receipt voucher for shares + admission fee + opening deposit. All or nothing.
    /// </summary>
    public static async Task<MemberDetail> AdmitAsync(NpgsqlConnection conn, RequestContext ctx, AdmitMember req)
    {
        ctx.Require("member.create");
        ctx.Require("txn.post");
        var documents = Validate(req);

        var memberId = await conn.InTransactionAsync(async tx =>
        {
            // Retrying the same admission returns the member created the first time
            var existing = await conn.QuerySingleOrDefaultAsync<long?>(
                "SELECT entity_id::bigint FROM audit_log WHERE action = 'MEMBER_ADMITTED' AND details->>'idempotencyKey' = @key",
                new { key = req.IdempotencyKey }, tx);
            if (existing is not null) return existing.Value;

            var day = await LedgerService.OpenDayAsync(conn, tx, ctx.BranchId);
            var drawer = await LedgerService.DrawerAsync(conn, tx, ctx.UserId, ctx.BranchId);

            var share = await ProductAsync(conn, tx, "SHARE");
            using var shareRules = JsonDocument.Parse(share.Rules);
            var faceValue = shareRules.RootElement.GetProperty("face_value").GetDecimal();
            var minShares = shareRules.RootElement.TryGetProperty("min_shares", out var mn) ? mn.GetInt32() : 1;
            var maxShares = shareRules.RootElement.TryGetProperty("max_shares", out var mx) ? mx.GetInt32() : int.MaxValue;
            var charges = await Settings.AdmissionCharges.ForAdmissionAsync(conn, tx, req.OptionalCharges);
            if (req.Shares < minShares || req.Shares > maxShares)
                throw new DomainException("SHARES_OUT_OF_RANGE", $"Shares must be between {minShares} and {maxShares}");

            ProductRow? savings = null;
            if (req.SavingsOpeningDeposit is > 0)
            {
                savings = await ProductAsync(conn, tx, "SAVINGS");
                var rules = SavingsRules.Parse(savings.Rules);
                if (req.SavingsOpeningDeposit < rules.MinOpening)
                    throw new DomainException("MIN_OPENING", $"Savings opening deposit must be at least {rules.MinOpening:0.00}");
            }

            var referrerId = await MemberIdAsync(conn, tx, req.ReferrerMemberNo, "Referrer");
            var id = await conn.ExecuteScalarAsync<long>(
                """
                INSERT INTO member (member_no, home_branch_id, name_en, name_kn, father_or_spouse, mother_name, gender,
                                    date_of_birth, marital_status, occupation, monthly_income, phone, whatsapp, email,
                                    address_en, aadhaar_last4, pan, voter_id, old_account_no, referrer_member_id,
                                    joined_on, created_by)
                VALUES (next_member_no(@branchId), @branchId, @NameEn, @NameKn, @FatherOrSpouse, @MotherName, @Gender,
                        @DateOfBirth, @MaritalStatus, @Occupation, @MonthlyIncome, @Phone, @Whatsapp, @Email,
                        @AddressEn, @AadhaarLast4, @Pan, @VoterId, @OldAccountNo, @referrerId,
                        @JoinedOn, @userId)
                RETURNING id
                """,
                new
                {
                    branchId = ctx.BranchId, userId = ctx.UserId, referrerId,
                    NameEn = req.NameEn.Trim(), NameKn = Clean(req.NameKn), FatherOrSpouse = Clean(req.FatherOrSpouse),
                    MotherName = Clean(req.MotherName), Gender = Clean(req.Gender), req.DateOfBirth,
                    MaritalStatus = Clean(req.MaritalStatus), Occupation = Clean(req.Occupation), req.MonthlyIncome,
                    Phone = Clean(req.Phone), Whatsapp = Clean(req.Whatsapp), Email = Clean(req.Email)?.ToLowerInvariant(),
                    AddressEn = FormatAddress(req.CurrentAddress), AadhaarLast4 = Clean(req.AadhaarLast4),
                    Pan = Clean(req.Pan)?.ToUpperInvariant(), VoterId = Clean(req.VoterId)?.ToUpperInvariant(),
                    OldAccountNo = Clean(req.OldAccountNo), req.JoinedOn
                }, tx);

            await SaveProfileAsync(conn, tx, ctx, id, req, documents);

            var shareAccount = await OpenAccountAsync(conn, tx, ctx, id, req.NameEn.Trim(), share, day);
            var shareAmount = faceValue * req.Shares;
            var total = shareAmount + charges.Sum(c => c.Amount) + (req.SavingsOpeningDeposit ?? 0);

            var lines = new List<PostingLine>
            {
                PostingLine.Dr("3102", total, drawer),
                PostingLine.Cr(share.ControlGl, shareAmount, shareAccount)
            };
            foreach (var c in charges) lines.Add(PostingLine.Cr(c.GlCode, c.Amount));
            if (savings is not null)
            {
                var sbAccount = await OpenAccountAsync(conn, tx, ctx, id, req.NameEn.Trim(), savings, day);
                lines.Add(PostingLine.Cr(savings.ControlGl, req.SavingsOpeningDeposit!.Value, sbAccount));
            }

            var voucher = await LedgerService.PostAsync(conn, tx, ctx.BranchId, day, VoucherTypes.Receipt, "MEMBER_ADMISSION",
                $"Admission: {req.NameEn.Trim()}, {req.Shares} shares", req.IdempotencyKey, ctx.UserId, lines);

            await Audit.WriteAsync(conn, tx, ctx, "MEMBER_ADMITTED", "member", id.ToString(),
                new { idempotencyKey = req.IdempotencyKey, voucher.VoucherNo, req.Shares, total, charges = charges.Select(c => c.Code), documents = documents.Select(d => d.Kind) });
            return id;
        });

        return await GetAsync(conn, ctx, memberId);
    }

    private sealed record ParsedDocument(string Kind, string ContentType, byte[] Content);

    private static async Task SaveProfileAsync(NpgsqlConnection conn, NpgsqlTransaction tx, RequestContext ctx,
        long id, AdmitMember req, IReadOnlyList<ParsedDocument> documents)
    {
        await InsertAddressesAsync(conn, tx, id, req.CurrentAddress, req.PermanentSameAsCurrent, req.PermanentAddress);
        await InsertFamilyAsync(conn, tx, id, req.Family ?? []);
        await InsertReferencesAsync(conn, tx, id, req.References ?? []);
        if (req.Bank is { } bank) await UpsertBankAsync(conn, tx, id, bank);

        foreach (var d in documents)
        {
            await conn.ExecuteAsync(
                "INSERT INTO member_document (member_id, kind, content_type, content, uploaded_by) VALUES (@id, @Kind, @ContentType, @Content, @userId)",
                new { id, d.Kind, d.ContentType, d.Content, userId = ctx.UserId }, tx);
        }
    }

    private static async Task InsertAddressesAsync(NpgsqlConnection conn, NpgsqlTransaction tx, long id,
        AddressInput? current, bool permanentSame, AddressInput? permanent)
    {
        const string insertAddress =
            """
            INSERT INTO member_address (member_id, kind, same_as_current, line, village_city, taluk, district, state, pin, landmark, residence_type)
            VALUES (@id, @kind, @same, @Line, @VillageCity, @Taluk, @District, coalesce(@State, 'Karnataka'), @Pin, @Landmark, @ResidenceType)
            """;
        if (current is not null)
            await conn.ExecuteAsync(insertAddress, AddressArgs(id, "CURRENT", false, current), tx);
        if (permanentSame)
            await conn.ExecuteAsync(insertAddress, AddressArgs(id, "PERMANENT", true, new AddressInput(null, null, null, null, null, null, null, null)), tx);
        else if (permanent is not null && !string.IsNullOrWhiteSpace(permanent.Line))
            await conn.ExecuteAsync(insertAddress, AddressArgs(id, "PERMANENT", false, permanent), tx);
    }

    private static async Task InsertFamilyAsync(NpgsqlConnection conn, NpgsqlTransaction tx, long id, IReadOnlyList<FamilyInput> family)
    {
        short seq = 0;
        foreach (var f in family)
        {
            var linked = await MemberIdAsync(conn, tx, f.LinkedMemberNo, "Family member");
            if (linked == id) throw new DomainException("VALIDATION", "a member cannot be their own family member");
            await conn.ExecuteAsync(
                """
                INSERT INTO member_family (member_id, seq, name, relationship, age, phone, is_dependent, is_nominee, nominee_percent, linked_member_id)
                VALUES (@id, @seq, @name, @relationship, @age, @phone, @dependent, @nominee, @percent, @linked)
                """,
                new
                {
                    id, seq = ++seq, name = f.Name.Trim(), relationship = f.Relationship.Trim(), age = (short?)f.Age,
                    phone = Clean(f.Phone), dependent = f.IsDependent, nominee = f.IsNominee,
                    percent = f.IsNominee ? f.NomineePercent : null, linked
                }, tx);
        }
    }

    private static async Task InsertReferencesAsync(NpgsqlConnection conn, NpgsqlTransaction tx, long id, IReadOnlyList<ReferenceInput> references)
    {
        short seq = 0;
        foreach (var r in references)
        {
            var linked = await MemberIdAsync(conn, tx, r.LinkedMemberNo, "Reference");
            await conn.ExecuteAsync(
                "INSERT INTO member_reference (member_id, seq, name, phone, relationship, linked_member_id) VALUES (@id, @seq, @name, @phone, @relationship, @linked)",
                new { id, seq = ++seq, name = r.Name.Trim(), phone = Clean(r.Phone), relationship = Clean(r.Relationship), linked }, tx);
        }
    }

    private static Task UpsertBankAsync(NpgsqlConnection conn, NpgsqlTransaction tx, long id, BankInput bank) =>
        conn.ExecuteAsync(
            """
            INSERT INTO member_bank (member_id, bank_name, holder_name, account_no, ifsc) VALUES (@id, @bankName, @holder, @account, @ifsc)
            ON CONFLICT (member_id) DO UPDATE SET bank_name = EXCLUDED.bank_name, holder_name = EXCLUDED.holder_name,
                                                 account_no = EXCLUDED.account_no, ifsc = EXCLUDED.ifsc
            """,
            new { id, bankName = bank.BankName.Trim(), holder = bank.HolderName.Trim(), account = bank.AccountNo.Trim(), ifsc = bank.Ifsc.Trim().ToUpperInvariant() }, tx);

    private static object AddressArgs(long id, string kind, bool same, AddressInput a) => new
    {
        id, kind, same, Line = Clean(a.Line), VillageCity = Clean(a.VillageCity), Taluk = Clean(a.Taluk),
        District = Clean(a.District), State = Clean(a.State), Pin = Clean(a.Pin), Landmark = Clean(a.Landmark),
        ResidenceType = Clean(a.ResidenceType)
    };

    private static string? FormatAddress(AddressInput? a) =>
        a is null ? null : string.Join(", ", new[] { a.Line, a.VillageCity, a.Taluk, a.District, a.Pin }
            .Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s!.Trim()));

    private static async Task<long?> MemberIdAsync(NpgsqlConnection conn, NpgsqlTransaction tx, string? memberNo, string what)
    {
        if (string.IsNullOrWhiteSpace(memberNo)) return null;
        return await conn.QuerySingleOrDefaultAsync<long?>(
                   "SELECT id FROM member WHERE member_no = @no", new { no = memberNo.Trim().ToUpperInvariant() }, tx)
               ?? throw new DomainException("MEMBER_NOT_FOUND", $"{what}: member {memberNo.Trim()} not found");
    }

    private sealed record MemberRow(long Id, string MemberNo, string NameEn, string? NameKn, string? Phone, string Status,
        string? FatherOrSpouse, string? MotherName, string? Gender, DateOnly? DateOfBirth, string? MaritalStatus,
        string? Occupation, decimal? MonthlyIncome, string? Whatsapp, string? Email, string? AddressEn, string? AddressKn,
        string? AadhaarLast4, string? Pan, string? VoterId, string? OldAccountNo, string? ReferrerMemberNo,
        DateOnly JoinedOn, string HomeBranchCode, string HomeBranchNameEn, string HomeBranchNameKn, string? ReferrerName, int Version, DateOnly? ClosedOn, string? ClosureReason, long? AdmissionVoucherId, string? AdmittedBy);

    private sealed record ProductRow(short Id, string Code, string ControlGl, string AccountPrefix, string Rules);

    private static async Task<ProductRow> ProductAsync(NpgsqlConnection conn, NpgsqlTransaction tx, string kind) =>
        await conn.QuerySingleOrDefaultAsync<ProductRow>(
            """
            SELECT id AS "Id", code AS "Code", control_gl_code AS "ControlGl", account_prefix AS "AccountPrefix", rules::text AS "Rules"
              FROM product WHERE kind = @kind AND is_active ORDER BY id LIMIT 1
            """, new { kind }, tx)
        ?? throw new DomainException("PRODUCT_MISSING", $"No active {kind.ToLowerInvariant()} product is set up");

    private static Task<string> OpenAccountAsync(NpgsqlConnection conn, NpgsqlTransaction tx, RequestContext ctx,
        long memberId, string ownerName, ProductRow product, DateOnly day) =>
        conn.ExecuteScalarAsync<string>(
            """
            INSERT INTO sub_account (account_no, branch_id, owner_type, member_id, product_id, owner_name, control_gl_code, opened_on)
            VALUES (next_account_no(@prefix, @branchId), @branchId, 'MEMBER', @memberId, @productId, @ownerName, @gl, @day)
            RETURNING account_no
            """,
            new { prefix = product.AccountPrefix, branchId = ctx.BranchId, memberId, productId = product.Id, ownerName, gl = product.ControlGl, day },
            tx)!;

    private static readonly string[] MaritalStatuses = ["SINGLE", "MARRIED", "WIDOWED", "SEPARATED"];
    private static readonly string[] ResidenceTypes = ["OWN", "RENTED", "FAMILY", "OTHER"];
    private static readonly string[] DocumentKinds = ["PHOTO", "SIGNATURE", "AADHAAR", "PAN", "VOTER", "DL"];
    private const int MaxDocumentBytes = 1_048_576;

    /// <summary>Checks the whole request and decodes the documents; every problem is reported at once.</summary>
    private static List<ParsedDocument> Validate(AdmitMember req)
    {
        var errors = new List<string>();
        CheckPerson(new PersonFields(req.NameEn, req.FatherOrSpouse, req.Gender, req.DateOfBirth, req.Phone, req.Whatsapp,
            req.Email, req.MaritalStatus, req.MonthlyIncome, req.AadhaarLast4, req.Pan), req.JoinedOn, errors);
        CheckAddresses(req.CurrentAddress, req.PermanentSameAsCurrent, req.PermanentAddress, errors);
        CheckFamily(req.Family ?? [], errors);
        CheckReferences(req.References ?? [], errors);
        if (req.Bank is { } bank) CheckBank(bank, requireAccountNo: true, errors);

        if (string.IsNullOrWhiteSpace(req.IdempotencyKey) || req.IdempotencyKey.Length < 8) errors.Add("idempotency key is required");
        if (req.SavingsOpeningDeposit is { } dep && (dep < 0 || decimal.Round(dep, 2) != dep)) errors.Add("opening deposit is invalid");

        var parsed = new List<ParsedDocument>();
        foreach (var d in req.Documents ?? [])
        {
            var doc = ParseDocument(d, errors);
            if (doc is null) continue;
            if (parsed.Any(p => p.Kind == doc.Kind)) { errors.Add($"{doc.Kind} sent twice"); continue; }
            parsed.Add(doc);
        }

        if (errors.Count > 0) throw new DomainException("VALIDATION", string.Join("; ", errors.Distinct()));
        return parsed;
    }

    /// <summary>Checks one picture: known type, Aadhaar digits covered, real image bytes, under 1 MB.</summary>
    private static ParsedDocument? ParseDocument(DocumentInput d, List<string> errors)
    {
        var kind = d.Kind?.ToUpperInvariant() ?? "";
        if (!DocumentKinds.Contains(kind)) { errors.Add($"unknown document type {d.Kind}"); return null; }
        if (kind == "AADHAAR" && !d.AadhaarMasked) { errors.Add("Aadhaar image must have the first 8 digits covered"); return null; }
        byte[] bytes;
        try { bytes = Convert.FromBase64String(d.Base64 ?? ""); }
        catch (FormatException) { errors.Add($"{kind} image could not be read"); return null; }
        if (bytes.Length == 0 || bytes.Length > MaxDocumentBytes) { errors.Add($"{kind} image must be under 1 MB"); return null; }
        if (!LooksLike(bytes, d.ContentType)) { errors.Add($"{kind} must be a JPG, PNG or WEBP image"); return null; }
        return new ParsedDocument(kind, d.ContentType, bytes);
    }

    private sealed record PersonFields(string? NameEn, string? FatherOrSpouse, string? Gender, DateOnly? DateOfBirth,
        string? Phone, string? Whatsapp, string? Email, string? MaritalStatus, decimal? MonthlyIncome, string? AadhaarLast4, string? Pan);

    private static void CheckPerson(PersonFields p, DateOnly joinedOn, List<string> errors)
    {
        if (string.IsNullOrWhiteSpace(p.NameEn) || p.NameEn.Trim().Length < 2) errors.Add("name is required");
        if (string.IsNullOrWhiteSpace(p.FatherOrSpouse)) errors.Add("father or spouse name is required");
        if (p.Gender is not ("M" or "F" or "O")) errors.Add("gender is required (M, F or O)");
        if (p.DateOfBirth is null) errors.Add("date of birth is required");
        else if (p.DateOfBirth > joinedOn.AddYears(-18)) errors.Add("member must be 18 or older");
        if (string.IsNullOrWhiteSpace(p.Phone)) errors.Add("mobile number is required");
        else if (!PhoneRx().IsMatch(p.Phone.Trim())) errors.Add("mobile must be a 10-digit Indian number");
        if (!string.IsNullOrWhiteSpace(p.Whatsapp) && !PhoneRx().IsMatch(p.Whatsapp.Trim())) errors.Add("WhatsApp number is invalid");
        if (!string.IsNullOrWhiteSpace(p.Email) && !EmailRx().IsMatch(p.Email.Trim())) errors.Add("email is invalid");
        if (p.MaritalStatus is not null && !MaritalStatuses.Contains(p.MaritalStatus)) errors.Add("marital status is invalid");
        if (p.MonthlyIncome is < 0) errors.Add("monthly income cannot be negative");
        if (!string.IsNullOrWhiteSpace(p.AadhaarLast4) && !Last4Rx().IsMatch(p.AadhaarLast4.Trim())) errors.Add("Aadhaar: enter only the last 4 digits");
        if (!string.IsNullOrWhiteSpace(p.Pan) && !PanRx().IsMatch(p.Pan.Trim().ToUpperInvariant())) errors.Add("PAN format is invalid");
    }

    private static void CheckAddresses(AddressInput? current, bool permanentSame, AddressInput? permanent, List<string> errors)
    {
        if (current is null || string.IsNullOrWhiteSpace(current.Line) || string.IsNullOrWhiteSpace(current.VillageCity))
            errors.Add("current address needs house/street and village or city");
        CheckAddress(current, "current", errors);
        if (!permanentSame) CheckAddress(permanent, "permanent", errors);
    }

    private static void CheckFamily(IReadOnlyList<FamilyInput> family, List<string> errors)
    {
        foreach (var f in family)
        {
            if (string.IsNullOrWhiteSpace(f.Name) || string.IsNullOrWhiteSpace(f.Relationship)) errors.Add("each family member needs a name and relationship");
            if (f.Age is < 0 or > 120) errors.Add($"age of {f.Name} is invalid");
            if (!string.IsNullOrWhiteSpace(f.Phone) && !PhoneRx().IsMatch(f.Phone.Trim())) errors.Add($"mobile of {f.Name} is invalid");
            if (f.IsNominee && f.NomineePercent is not (> 0 and <= 100)) errors.Add($"nominee share of {f.Name} must be between 1 and 100");
        }
        var nominees = family.Where(f => f.IsNominee).ToList();
        if (nominees.Count > 0 && nominees.Sum(f => f.NomineePercent ?? 0) != 100) errors.Add("nominee shares must add up to 100%");
    }

    private static void CheckReferences(IReadOnlyList<ReferenceInput> references, List<string> errors)
    {
        foreach (var r in references)
        {
            if (string.IsNullOrWhiteSpace(r.Name)) errors.Add("each reference needs a name");
            if (!string.IsNullOrWhiteSpace(r.Phone) && !PhoneRx().IsMatch(r.Phone.Trim())) errors.Add($"mobile of reference {r.Name} is invalid");
        }
    }

    private static void CheckBank(BankInput bank, bool requireAccountNo, List<string> errors)
    {
        if (string.IsNullOrWhiteSpace(bank.BankName) || string.IsNullOrWhiteSpace(bank.HolderName)) errors.Add("bank name and account holder are required");
        if ((requireAccountNo || !string.IsNullOrWhiteSpace(bank.AccountNo)) && !AccountRx().IsMatch(bank.AccountNo?.Trim() ?? ""))
            errors.Add("bank account number must be 6 to 20 digits");
        if (!IfscRx().IsMatch(bank.Ifsc?.Trim().ToUpperInvariant() ?? "")) errors.Add("IFSC must look like SBIN0001234");
    }

    private static void CheckAddress(AddressInput? a, string which, List<string> errors)
    {
        if (a is null) return;
        if (!string.IsNullOrWhiteSpace(a.Pin) && !PinRx().IsMatch(a.Pin.Trim())) errors.Add($"{which} address PIN must be 6 digits");
        if (a.ResidenceType is not null && !ResidenceTypes.Contains(a.ResidenceType)) errors.Add($"{which} address residence type is invalid");
    }

    /// <summary>Checks the file's first bytes, so a renamed file of another type is refused.</summary>
    internal static bool LooksLike(byte[] b, string contentType) => contentType switch
    {
        "image/jpeg" => b.Length > 3 && b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF,
        "image/png" => b.Length > 8 && b[0] == 0x89 && b[1] == 0x50 && b[2] == 0x4E && b[3] == 0x47,
        "image/webp" => b.Length > 12 && Encoding.ASCII.GetString(b, 0, 4) == "RIFF" && Encoding.ASCII.GetString(b, 8, 4) == "WEBP",
        _ => false
    };

    private static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    [GeneratedRegex("^[6-9][0-9]{9}$")] private static partial Regex PhoneRx();
    [GeneratedRegex("^[0-9]{4}$")] private static partial Regex Last4Rx();
    [GeneratedRegex("^[A-Z]{5}[0-9]{4}[A-Z]$")] private static partial Regex PanRx();
    [GeneratedRegex("^[1-9][0-9]{5}$")] private static partial Regex PinRx();
    [GeneratedRegex("^[0-9]{6,20}$")] private static partial Regex AccountRx();
    [GeneratedRegex("^[A-Z]{4}0[A-Z0-9]{6}$")] private static partial Regex IfscRx();
    [GeneratedRegex(@"^[^@\s]+@[^@\s]+\.[^@\s]+$")] private static partial Regex EmailRx();
}

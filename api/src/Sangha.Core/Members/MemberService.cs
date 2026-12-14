using System.Text.Json;
using System.Text.RegularExpressions;
using Dapper;
using Npgsql;
using Sangha.Core.Accounts;
using Sangha.Core.Common;
using Sangha.Core.Data;
using Sangha.Core.Ledger;

namespace Sangha.Core.Members;

public sealed record MemberSummary(long Id, string MemberNo, string NameEn, string? NameKn, string? Phone, string Status);

public sealed record MemberDetail(long Id, string MemberNo, string NameEn, string? NameKn, string? Phone, string Status,
    string? FatherOrSpouse, string? Gender, DateOnly? DateOfBirth, string? AddressEn, string? AddressKn,
    string? AadhaarLast4, DateOnly JoinedOn, string HomeBranchCode, IReadOnlyList<AccountDto> Accounts);

public sealed record Nominee(string Name, string Relationship);

public sealed record AdmitMember(
    string NameEn, string? NameKn, string? FatherOrSpouse, string? Gender, DateOnly? DateOfBirth, string? Phone,
    string? AddressEn, string? AddressKn, string? AadhaarLast4, string? Pan, DateOnly JoinedOn, Nominee? Nominee,
    int Shares, decimal? SavingsOpeningDeposit, string IdempotencyKey);

public sealed record PagedResult<T>(IReadOnlyList<T> Items, int Total);

public static partial class MemberService
{
    public static async Task<PagedResult<MemberSummary>> SearchAsync(NpgsqlConnection conn, RequestContext ctx, string? q, int page, int pageSize)
    {
        ctx.Require("member.view");
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 100);
        var term = (q ?? "").Trim();
        const string where =
            """
             WHERE (@term = ''
                OR m.member_no ILIKE @prefix
                OR m.name_en ILIKE @contains
                OR m.name_kn ILIKE @contains
                OR m.phone = @term
                OR EXISTS (SELECT 1 FROM sub_account s WHERE s.member_id = m.id AND s.account_no ILIKE @prefix))
            """;
        var args = new { term, prefix = term + "%", contains = "%" + term + "%", offset = (page - 1) * pageSize, pageSize };
        var total = await conn.ExecuteScalarAsync<int>("SELECT count(*) FROM member m" + where, args);
        var items = (await conn.QueryAsync<MemberSummary>(
            """
            SELECT m.id AS "Id", m.member_no AS "MemberNo", m.name_en AS "NameEn", m.name_kn AS "NameKn",
                   m.phone AS "Phone", m.status AS "Status"
              FROM member m
            """ + where + " ORDER BY m.id DESC OFFSET @offset LIMIT @pageSize", args)).ToList();
        return new PagedResult<MemberSummary>(items, total);
    }

    public static async Task<MemberDetail> GetAsync(NpgsqlConnection conn, RequestContext ctx, long memberId)
    {
        ctx.Require("member.view");
        var row = await conn.QuerySingleOrDefaultAsync<MemberRow>(
            """
            SELECT m.id AS "Id", m.member_no AS "MemberNo", m.name_en AS "NameEn", m.name_kn AS "NameKn",
                   m.phone AS "Phone", m.status AS "Status", m.father_or_spouse AS "FatherOrSpouse",
                   m.gender::text AS "Gender", m.date_of_birth AS "DateOfBirth", m.address_en AS "AddressEn",
                   m.address_kn AS "AddressKn", m.aadhaar_last4::text AS "AadhaarLast4", m.joined_on AS "JoinedOn",
                   b.code AS "HomeBranchCode"
              FROM member m JOIN branch b ON b.id = m.home_branch_id
             WHERE m.id = @memberId
            """, new { memberId }) ?? throw DomainException.NotFound("Member");
        var accounts = await AccountService.ForMemberAsync(conn, memberId);
        return new MemberDetail(row.Id, row.MemberNo, row.NameEn, row.NameKn, row.Phone, row.Status, row.FatherOrSpouse,
            row.Gender, row.DateOfBirth, row.AddressEn, row.AddressKn, row.AadhaarLast4, row.JoinedOn, row.HomeBranchCode, accounts);
    }

    /// <summary>
    /// Admission in one step: member record, share account, savings account (optional) and one
    /// cash receipt voucher for shares + admission fee + opening deposit.
    /// </summary>
    public static async Task<MemberDetail> AdmitAsync(NpgsqlConnection conn, RequestContext ctx, AdmitMember req)
    {
        ctx.Require("member.create");
        ctx.Require("txn.post");
        Validate(req);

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
            var admissionFee = shareRules.RootElement.TryGetProperty("admission_fee", out var af) ? af.GetDecimal() : 0m;
            var feeGl = shareRules.RootElement.TryGetProperty("admission_fee_gl", out var fg) ? fg.GetString()! : "4401";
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

            var id = await conn.ExecuteScalarAsync<long>(
                """
                INSERT INTO member (member_no, home_branch_id, name_en, name_kn, father_or_spouse, gender, date_of_birth, phone,
                                    address_en, address_kn, aadhaar_last4, pan, joined_on, created_by)
                VALUES (next_member_no(@branchId), @branchId, @NameEn, @NameKn, @FatherOrSpouse, @Gender, @DateOfBirth, @Phone,
                        @AddressEn, @AddressKn, @AadhaarLast4, @Pan, @JoinedOn, @userId)
                RETURNING id
                """,
                new
                {
                    branchId = ctx.BranchId, userId = ctx.UserId,
                    NameEn = req.NameEn.Trim(), NameKn = Clean(req.NameKn), FatherOrSpouse = Clean(req.FatherOrSpouse),
                    Gender = Clean(req.Gender), req.DateOfBirth, Phone = Clean(req.Phone), AddressEn = Clean(req.AddressEn),
                    AddressKn = Clean(req.AddressKn), AadhaarLast4 = Clean(req.AadhaarLast4), Pan = Clean(req.Pan)?.ToUpperInvariant(),
                    req.JoinedOn
                }, tx);

            if (req.Nominee is { } nominee && !string.IsNullOrWhiteSpace(nominee.Name))
            {
                await conn.ExecuteAsync(
                    "INSERT INTO member_nominee (member_id, name, relationship) VALUES (@id, @name, @relationship)",
                    new { id, name = nominee.Name.Trim(), relationship = nominee.Relationship.Trim() }, tx);
            }

            var shareAccount = await OpenAccountAsync(conn, tx, ctx, id, req.NameEn.Trim(), share, day);
            var shareAmount = faceValue * req.Shares;
            var total = shareAmount + admissionFee + (req.SavingsOpeningDeposit ?? 0);

            var lines = new List<PostingLine>
            {
                PostingLine.Dr("3102", total, drawer),
                PostingLine.Cr(share.ControlGl, shareAmount, shareAccount)
            };
            if (admissionFee > 0) lines.Add(PostingLine.Cr(feeGl, admissionFee));
            if (savings is not null)
            {
                var sbAccount = await OpenAccountAsync(conn, tx, ctx, id, req.NameEn.Trim(), savings, day);
                lines.Add(PostingLine.Cr(savings.ControlGl, req.SavingsOpeningDeposit!.Value, sbAccount));
            }

            var voucher = await LedgerService.PostAsync(conn, tx, ctx.BranchId, day, VoucherTypes.Receipt, "MEMBER_ADMISSION",
                $"Admission: {req.NameEn.Trim()}, {req.Shares} shares", req.IdempotencyKey, ctx.UserId, lines);

            await Audit.WriteAsync(conn, tx, ctx, "MEMBER_ADMITTED", "member", id.ToString(),
                new { idempotencyKey = req.IdempotencyKey, voucher.VoucherNo, req.Shares, total });
            return id;
        });

        return await GetAsync(conn, ctx, memberId);
    }

    private sealed record MemberRow(long Id, string MemberNo, string NameEn, string? NameKn, string? Phone, string Status,
        string? FatherOrSpouse, string? Gender, DateOnly? DateOfBirth, string? AddressEn, string? AddressKn,
        string? AadhaarLast4, DateOnly JoinedOn, string HomeBranchCode);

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

    private static void Validate(AdmitMember req)
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(req.NameEn) || req.NameEn.Trim().Length < 2) errors.Add("name is required");
        if (!string.IsNullOrWhiteSpace(req.Phone) && !PhoneRx().IsMatch(req.Phone.Trim())) errors.Add("phone must be a 10-digit Indian mobile number");
        if (!string.IsNullOrWhiteSpace(req.AadhaarLast4) && !Last4Rx().IsMatch(req.AadhaarLast4.Trim())) errors.Add("Aadhaar: enter only the last 4 digits");
        if (!string.IsNullOrWhiteSpace(req.Pan) && !PanRx().IsMatch(req.Pan.Trim().ToUpperInvariant())) errors.Add("PAN format is invalid");
        if (req.Gender is not null and not ("M" or "F" or "O")) errors.Add("gender must be M, F or O");
        if (req.DateOfBirth is { } dob && dob > req.JoinedOn.AddYears(-18)) errors.Add("member must be 18 or older");
        if (string.IsNullOrWhiteSpace(req.IdempotencyKey) || req.IdempotencyKey.Length < 8) errors.Add("idempotency key is required");
        if (req.SavingsOpeningDeposit is { } dep && (dep < 0 || decimal.Round(dep, 2) != dep)) errors.Add("opening deposit is invalid");
        if (errors.Count > 0) throw new DomainException("VALIDATION", string.Join("; ", errors));
    }

    private static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    [GeneratedRegex("^[6-9][0-9]{9}$")] private static partial Regex PhoneRx();
    [GeneratedRegex("^[0-9]{4}$")] private static partial Regex Last4Rx();
    [GeneratedRegex("^[A-Z]{5}[0-9]{4}[A-Z]$")] private static partial Regex PanRx();
}

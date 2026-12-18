using System.Globalization;
using Dapper;
using Npgsql;
using Sangha.Core.Common;
using Sangha.Core.Data;
using Sangha.Core.Ledger;

namespace Sangha.Core.Accounts;

public sealed record ChequeReceiveInput(long MemberId, string Purpose, string? ForAccountNo, string ChequeNo, DateOnly ChequeDate, string DraweeBank,
    string? DrawerName, decimal Amount, string? Notes, string IdempotencyKey);
public sealed record ChequeDepositInput(string BankGl);
public sealed record ChequeClearInput(string IdempotencyKey);
/// <summary>ChargeFrom: CASH (paid at the counter) or SB (taken from the member's savings).</summary>
public sealed record ChequeBounceInput(string Reason, decimal Charge, string? ChargeFrom, string IdempotencyKey);
public sealed record ChequeReturnInput(string Reason);

public sealed record ChequeBank(string Code, string NameEn, string NameKn);

public sealed record ChequeView(long Id, long MemberId, string MemberNo, string MemberName, string? MemberNameKn, string? Phone, string SbAccountNo,
    string Purpose, string? ForAccountNo, string ChequeNo, DateOnly ChequeDate, string DraweeBank, string? DrawerName, decimal Amount, string Status,
    DateOnly ReceivedOn, string ReceivedBy, DateOnly? DepositedOn, string? DepositedGl, string? BankName, DateOnly? ClearedOn, string? ClearedBy,
    long? VoucherId, string? VoucherNo, DateOnly? BouncedOn, string? BounceReason, decimal BounceCharge, string? BounceVoucherNo, string? Notes,
    bool PostDated, bool Stale, decimal SbBalance, string? ForLink, string? ForStatus);

public sealed record ChequeList(IReadOnlyList<ChequeView> Items, int InHand, int AtBank, int Cleared, int Bounced, decimal InHandAmount, decimal AtBankAmount);

/// <summary>
/// Cheques members bring in. The usual co-operative practice is followed: an acknowledgement, not a receipt; the cheque is
/// sent to the sangha's bank; the member's savings account is credited only when the bank has credited the sangha.
/// From savings it then pays a loan, an FD or anything else in the usual way.
/// </summary>
public static class ChequeService
{
    public static readonly string[] Purposes = ["LOAN_CLOSE", "LOAN_PAYMENT", "SAVINGS", "FD", "RD", "OTHER"];
    private const string CashGl = "3102", ChargeGl = "4409";
    /// <summary>A cheque is valid for three months from its date (RBI, since April 2012).</summary>
    public static DateOnly StaleAfter(DateOnly chequeDate) => chequeDate.AddMonths(3);

    public static async Task<IReadOnlyList<ChequeBank>> BanksAsync(NpgsqlConnection conn, RequestContext ctx)
    {
        ctx.Require("member.view");
        return (await conn.QueryAsync<ChequeBank>(
            """
            SELECT code AS "Code", name_en AS "NameEn", coalesce(name_kn, name_en) AS "NameKn"
              FROM gl_account WHERE parent_code = '3200' AND level = 3 AND is_active ORDER BY code
            """)).ToList();
    }

    private const string Select = """
        SELECT c.id AS "Id", c.member_id AS "MemberId", m.member_no AS "MemberNo", m.name_en AS "MemberName", m.name_kn AS "MemberNameKn", m.phone AS "Phone",
               sb.account_no AS "SbAccountNo", c.purpose AS "Purpose", c.for_account_no AS "ForAccountNo", c.cheque_no AS "ChequeNo",
               c.cheque_date AS "ChequeDate", c.drawee_bank AS "DraweeBank", c.drawer_name AS "DrawerName", c.amount AS "Amount", c.status AS "Status",
               c.received_on AS "ReceivedOn", ru.full_name AS "ReceivedBy", c.deposited_on AS "DepositedOn", c.deposited_gl AS "DepositedGl",
               g.name_en AS "BankName", c.cleared_on AS "ClearedOn", cu.full_name AS "ClearedBy", c.voucher_id AS "VoucherId", v.voucher_no AS "VoucherNo",
               c.bounced_on AS "BouncedOn", c.bounce_reason AS "BounceReason", c.bounce_charge AS "BounceCharge", bv.voucher_no AS "BounceVoucherNo",
               c.notes AS "Notes", false AS "PostDated", false AS "Stale", coalesce(ab.balance, 0) AS "SbBalance",
               CASE WHEN ln.id IS NOT NULL THEN '/loans/' || ln.id WHEN gl.id IS NOT NULL THEN '/gold/' || gl.id WHEN dl.id IS NOT NULL THEN '/dl/' || dl.id
                    WHEN fp.kind = 'FIXED' THEN '/fd/' || fa.account_no WHEN fp.kind = 'RECURRING' THEN '/rd/' || fa.account_no
                    WHEN fp.kind = 'PIGMY' THEN '/pigmy/' || fa.account_no END AS "ForLink",
               fa.status AS "ForStatus"
          FROM cheque_inward c
          JOIN member m ON m.id = c.member_id
          JOIN sub_account sb ON sb.id = c.sb_sub_account_id
          LEFT JOIN account_balance ab ON ab.sub_account_id = sb.id
          JOIN app_user ru ON ru.id = c.received_by
          LEFT JOIN app_user cu ON cu.id = c.closed_by
          LEFT JOIN gl_account g ON g.code = c.deposited_gl
          LEFT JOIN voucher v ON v.id = c.voucher_id
          LEFT JOIN voucher bv ON bv.id = c.bounce_voucher_id
          LEFT JOIN sub_account fa ON fa.account_no = c.for_account_no
          LEFT JOIN product fp ON fp.id = fa.product_id
          LEFT JOIN ln_loan ln ON ln.sub_account_id = fa.id
          LEFT JOIN gold_loan gl ON gl.sub_account_id = fa.id
          LEFT JOIN dl_loan dl ON dl.sub_account_id = fa.id
        """;

    private static async Task<DateOnly> DayAsync(NpgsqlConnection conn, NpgsqlTransaction? tx, short branchId) =>
        await LedgerService.OpenDayAsync(conn, tx, branchId);

    private static ChequeView Mark(ChequeView c, DateOnly day) => c with
    {
        PostDated = c.Status == "RECEIVED" && c.ChequeDate > day,
        Stale = c.Status is "RECEIVED" or "DEPOSITED" && day >= StaleAfter(c.ChequeDate),
    };

    public static async Task<ChequeView> GetAsync(NpgsqlConnection conn, RequestContext ctx, long id, NpgsqlTransaction? tx = null)
    {
        ctx.Require("member.view");
        var c = await conn.QuerySingleOrDefaultAsync<ChequeView>(Select + " WHERE c.id = @id AND c.branch_id = @b", new { id, b = ctx.BranchId }, tx)
            ?? throw DomainException.NotFound("Cheque");
        var day = await conn.ExecuteScalarAsync<DateOnly?>("SELECT business_date FROM business_day WHERE branch_id = @b ORDER BY business_date DESC LIMIT 1",
            new { b = ctx.BranchId }, tx) ?? DateOnly.FromDateTime(DateTime.Today);
        return Mark(c, day);
    }

    public static async Task<ChequeList> ListAsync(NpgsqlConnection conn, RequestContext ctx, string? status, string? q, long? memberId)
    {
        ctx.Require("member.view");
        var term = string.IsNullOrWhiteSpace(q) ? null : q.Trim();
        var rows = (await conn.QueryAsync<ChequeView>(
            Select + """
             WHERE c.branch_id = @b
               AND (@status::text IS NULL OR c.status = @status OR (@status = 'OPEN' AND c.status IN ('RECEIVED', 'DEPOSITED')))
               AND (@memberId::bigint IS NULL OR c.member_id = @memberId)
               AND (@q::text IS NULL OR c.cheque_no LIKE @q || '%' OR m.member_no ILIKE @q || '%' OR m.name_en ILIKE '%' || @q || '%' OR c.drawee_bank ILIKE '%' || @q || '%')
             ORDER BY CASE c.status WHEN 'DEPOSITED' THEN 0 WHEN 'RECEIVED' THEN 1 ELSE 2 END, c.id DESC
             LIMIT 300
            """, new { b = ctx.BranchId, status = string.IsNullOrWhiteSpace(status) ? null : status.ToUpperInvariant(), memberId, q = term })).ToList();
        var counts = await conn.QuerySingleAsync<(int InHand, int AtBank, int Cleared, int Bounced, decimal InHandAmount, decimal AtBankAmount)>(
            """
            SELECT count(*) FILTER (WHERE status = 'RECEIVED')::int, count(*) FILTER (WHERE status = 'DEPOSITED')::int,
                   count(*) FILTER (WHERE status = 'CLEARED')::int, count(*) FILTER (WHERE status = 'BOUNCED')::int,
                   coalesce(sum(amount) FILTER (WHERE status = 'RECEIVED'), 0), coalesce(sum(amount) FILTER (WHERE status = 'DEPOSITED'), 0)
              FROM cheque_inward WHERE branch_id = @b
            """, new { b = ctx.BranchId });
        var day = await conn.ExecuteScalarAsync<DateOnly?>("SELECT business_date FROM business_day WHERE branch_id = @b ORDER BY business_date DESC LIMIT 1",
            new { b = ctx.BranchId }) ?? DateOnly.FromDateTime(DateTime.Today);
        return new ChequeList(rows.Select(r => Mark(r, day)).ToList(), counts.InHand, counts.AtBank, counts.Cleared, counts.Bounced, counts.InHandAmount, counts.AtBankAmount);
    }

    /// <summary>Takes a cheque in. Nothing is posted: the member gets an acknowledgement, subject to realisation.</summary>
    public static async Task<ChequeView> ReceiveAsync(NpgsqlConnection conn, RequestContext ctx, ChequeReceiveInput req)
    {
        ctx.Require("txn.post");
        if (string.IsNullOrWhiteSpace(req.IdempotencyKey)) throw new DomainException("VALIDATION", "idempotencyKey is required");
        if (!Purposes.Contains(req.Purpose)) throw new DomainException("VALIDATION", "choose what the cheque is for");
        var chequeNo = (req.ChequeNo ?? "").Trim();
        if (chequeNo.Length != 6 || !chequeNo.All(char.IsAsciiDigit)) throw new DomainException("VALIDATION", "a cheque number has 6 digits");
        if (string.IsNullOrWhiteSpace(req.DraweeBank)) throw new DomainException("VALIDATION", "enter the bank the cheque is drawn on");
        if (req.Amount <= 0 || decimal.Round(req.Amount, 2) != req.Amount) throw new DomainException("VALIDATION", "enter the amount in rupees and paise");
        var existing = await conn.ExecuteScalarAsync<long?>("SELECT id FROM cheque_inward WHERE idempotency_key = @k", new { k = req.IdempotencyKey });
        if (existing is { } done) return await GetAsync(conn, ctx, done);

        return await conn.InTransactionAsync(async tx =>
        {
            var day = await DayAsync(conn, tx, ctx.BranchId);
            if (day >= StaleAfter(req.ChequeDate)) throw new DomainException("CHEQUE_STALE", $"This cheque is more than three months old (dated {req.ChequeDate:dd-MM-yyyy}); banks will not pay it");
            if (req.ChequeDate > day.AddMonths(3)) throw new DomainException("VALIDATION", "the cheque date is too far ahead; check it");
            var member = await conn.QuerySingleOrDefaultAsync<(string Status, string MemberNo)?>(
                "SELECT status, member_no FROM member WHERE id = @id", new { id = req.MemberId }, tx) ?? throw DomainException.NotFound("Member");
            if (member.Status != "ACTIVE") throw new DomainException("MEMBER_NOT_ACTIVE", "This member is not active");
            var sb = await conn.QuerySingleOrDefaultAsync<long?>(
                """
                SELECT s.id FROM sub_account s JOIN product p ON p.id = s.product_id
                 WHERE s.member_id = @m AND p.kind = 'SAVINGS' AND s.status = 'ACTIVE' ORDER BY s.id LIMIT 1
                """, new { m = req.MemberId }, tx)
                ?? throw new DomainException("NO_SAVINGS", "A cheque is credited to the member's savings account first: open a savings account for this member");
            var forAccount = string.IsNullOrWhiteSpace(req.ForAccountNo) ? null : req.ForAccountNo.Trim().ToUpperInvariant();
            if (forAccount is not null && !await conn.ExecuteScalarAsync<bool>(
                    "SELECT EXISTS (SELECT 1 FROM sub_account WHERE account_no = @a AND member_id = @m)", new { a = forAccount, m = req.MemberId }, tx))
                throw new DomainException("VALIDATION", $"{forAccount} is not this member's account");
            long id;
            try
            {
                id = await conn.ExecuteScalarAsync<long>(
                    """
                    INSERT INTO cheque_inward (branch_id, member_id, sb_sub_account_id, purpose, for_account_no, cheque_no, cheque_date, drawee_bank,
                                               drawer_name, amount, received_on, received_by, notes, idempotency_key)
                    VALUES (@b, @m, @sb, @purpose, @forAccount, @chequeNo, @ChequeDate, @bank, @drawer, @Amount, @day, @u, @notes, @key)
                    RETURNING id
                    """, new
                    {
                        b = ctx.BranchId, m = req.MemberId, sb, purpose = req.Purpose, forAccount, chequeNo, req.ChequeDate, bank = req.DraweeBank.Trim(),
                        drawer = string.IsNullOrWhiteSpace(req.DrawerName) ? null : req.DrawerName.Trim(), req.Amount, day, u = ctx.UserId,
                        notes = string.IsNullOrWhiteSpace(req.Notes) ? null : req.Notes.Trim(), key = req.IdempotencyKey,
                    }, tx);
            }
            catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UniqueViolation && ex.ConstraintName == "ux_cheque_live")
            {
                throw DomainException.Conflict("CHEQUE_DUPLICATE", $"Cheque {chequeNo} of {req.DraweeBank.Trim()} for this amount is already entered");
            }
            await Audit.WriteAsync(conn, tx, ctx, "CHEQUE_RECEIVED", "cheque", id.ToString(CultureInfo.InvariantCulture),
                new { member.MemberNo, chequeNo, bank = req.DraweeBank, req.Amount, req.Purpose, forAccount });
            return await GetAsync(conn, ctx, id, tx);
        });
    }

    private static async Task<ChequeView> LockAsync(NpgsqlConnection conn, NpgsqlTransaction tx, RequestContext ctx, long id)
    {
        await conn.ExecuteAsync("SELECT 1 FROM cheque_inward WHERE id = @id AND branch_id = @b FOR UPDATE", new { id, b = ctx.BranchId }, tx);
        return await GetAsync(conn, ctx, id, tx);
    }

    /// <summary>The cheque has been paid into the sangha's bank account. Still nothing is posted until the bank credits it.</summary>
    public static async Task<ChequeView> DepositAsync(NpgsqlConnection conn, RequestContext ctx, long id, ChequeDepositInput req)
    {
        ctx.Require("txn.post");
        return await conn.InTransactionAsync(async tx =>
        {
            var c = await LockAsync(conn, tx, ctx, id);
            if (c.Status != "RECEIVED") throw DomainException.Conflict("CHEQUE_NOT_IN_HAND", "Only a cheque still in the office can be sent to the bank");
            var day = await DayAsync(conn, tx, ctx.BranchId);
            if (c.ChequeDate > day) throw new DomainException("CHEQUE_POST_DATED", $"This cheque is dated {c.ChequeDate:dd-MM-yyyy}; it can be paid into the bank only from that day");
            if (day >= StaleAfter(c.ChequeDate)) throw new DomainException("CHEQUE_STALE", "This cheque is more than three months old; hand it back to the member");
            if (!(await BanksAsync(conn, ctx)).Any(b => b.Code == req.BankGl)) throw new DomainException("VALIDATION", "choose the sangha's bank account");
            await conn.ExecuteAsync(
                "UPDATE cheque_inward SET status = 'DEPOSITED', deposited_on = @day, deposited_gl = @gl, deposited_by = @u WHERE id = @id",
                new { id, day, gl = req.BankGl, u = ctx.UserId }, tx);
            await Audit.WriteAsync(conn, tx, ctx, "CHEQUE_DEPOSITED", "cheque", id.ToString(CultureInfo.InvariantCulture), new { c.ChequeNo, c.Amount, bank = req.BankGl });
            return await GetAsync(conn, ctx, id, tx);
        });
    }

    /// <summary>The bank has credited the cheque: the member's savings is credited from the bank account (Dr bank, Cr savings).</summary>
    public static async Task<ChequeView> ClearAsync(NpgsqlConnection conn, RequestContext ctx, long id, ChequeClearInput req)
    {
        ctx.Require("txn.approve");
        if (string.IsNullOrWhiteSpace(req.IdempotencyKey)) throw new DomainException("VALIDATION", "idempotencyKey is required");
        return await conn.InTransactionAsync(async tx =>
        {
            var c = await LockAsync(conn, tx, ctx, id);
            if (c.Status == "CLEARED") return c;
            if (c.Status != "DEPOSITED") throw DomainException.Conflict("CHEQUE_NOT_AT_BANK", "Only a cheque sent to the bank can be marked cleared");
            var day = await DayAsync(conn, tx, ctx.BranchId);
            var sbGl = await conn.ExecuteScalarAsync<string>("SELECT control_gl_code FROM sub_account WHERE account_no = @a", new { a = c.SbAccountNo }, tx);
            var voucher = await LedgerService.PostAsync(conn, tx, ctx.BranchId, day, VoucherTypes.Transfer, "CHQ_CLEAR",
                $"Cheque {c.ChequeNo} of {c.DraweeBank} dated {c.ChequeDate:dd-MM-yyyy} cleared in {c.BankName}; credited to {c.SbAccountNo}"
                + (c.ForAccountNo is null ? "" : $" for {c.ForAccountNo}"),
                req.IdempotencyKey, ctx.UserId,
                [PostingLine.Dr(c.DepositedGl!, c.Amount), PostingLine.Cr(sbGl!, c.Amount, c.SbAccountNo)]);
            await conn.ExecuteAsync(
                "UPDATE cheque_inward SET status = 'CLEARED', cleared_on = @day, cleared_by = @u, closed_by = @u, voucher_id = @v WHERE id = @id",
                new { id, day, u = ctx.UserId, v = voucher.Id }, tx);
            await Audit.WriteAsync(conn, tx, ctx, "CHEQUE_CLEARED", "voucher", voucher.VoucherNo, new { c.ChequeNo, c.Amount, c.SbAccountNo, c.ForAccountNo });
            return await GetAsync(conn, ctx, id, tx);
        });
    }

    /// <summary>The bank returned the cheque unpaid. Nothing was credited, so nothing is undone; a return charge may be recovered.</summary>
    public static async Task<ChequeView> BounceAsync(NpgsqlConnection conn, RequestContext ctx, long id, ChequeBounceInput req)
    {
        ctx.Require("txn.approve");
        if (string.IsNullOrWhiteSpace(req.Reason)) throw new DomainException("VALIDATION", "write the reason the bank gave, for example 'funds insufficient'");
        if (req.Charge < 0 || decimal.Round(req.Charge, 2) != req.Charge) throw new DomainException("VALIDATION", "the charge is in rupees and paise");
        if (req.Charge > 0 && req.ChargeFrom is not ("CASH" or "SB")) throw new DomainException("VALIDATION", "take the charge in cash or from the member's savings");
        if (string.IsNullOrWhiteSpace(req.IdempotencyKey)) throw new DomainException("VALIDATION", "idempotencyKey is required");
        return await conn.InTransactionAsync(async tx =>
        {
            var c = await LockAsync(conn, tx, ctx, id);
            if (c.Status == "BOUNCED") return c;
            if (c.Status != "DEPOSITED") throw DomainException.Conflict("CHEQUE_NOT_AT_BANK", "Only a cheque sent to the bank can come back unpaid");
            var day = await DayAsync(conn, tx, ctx.BranchId);
            long? chargeVoucher = null;
            if (req.Charge > 0)
            {
                var from = req.ChargeFrom == "CASH"
                    ? PostingLine.Dr(CashGl, req.Charge, await LedgerService.DrawerAsync(conn, tx, ctx.UserId, ctx.BranchId))
                    : PostingLine.Dr(await conn.ExecuteScalarAsync<string>("SELECT control_gl_code FROM sub_account WHERE account_no = @a", new { a = c.SbAccountNo }, tx) ?? "2101",
                        req.Charge, c.SbAccountNo);
                var v = await LedgerService.PostAsync(conn, tx, ctx.BranchId, day, req.ChargeFrom == "CASH" ? VoucherTypes.Receipt : VoucherTypes.Transfer, "CHQ_RETURN_CHARGE",
                    $"Return charge for cheque {c.ChequeNo} of {c.DraweeBank} ({req.Reason.Trim()}), {c.MemberNo}", req.IdempotencyKey, ctx.UserId,
                    [from, PostingLine.Cr(ChargeGl, req.Charge)]);
                chargeVoucher = v.Id;
            }
            await conn.ExecuteAsync(
                """
                UPDATE cheque_inward SET status = 'BOUNCED', bounced_on = @day, bounce_reason = @reason, bounce_charge = @charge,
                       bounce_voucher_id = @v, closed_by = @u WHERE id = @id
                """, new { id, day, reason = req.Reason.Trim(), charge = req.Charge, v = chargeVoucher, u = ctx.UserId }, tx);
            await Audit.WriteAsync(conn, tx, ctx, "CHEQUE_BOUNCED", "cheque", id.ToString(CultureInfo.InvariantCulture),
                new { c.ChequeNo, c.Amount, c.MemberNo, reason = req.Reason, charge = req.Charge, from = req.ChargeFrom });
            return await GetAsync(conn, ctx, id, tx);
        });
    }

    /// <summary>Handed back to the member before it went to the bank (wrong amount, stale, member pays another way).</summary>
    public static async Task<ChequeView> ReturnAsync(NpgsqlConnection conn, RequestContext ctx, long id, ChequeReturnInput req)
    {
        ctx.Require("txn.post");
        if (string.IsNullOrWhiteSpace(req.Reason)) throw new DomainException("VALIDATION", "write why the cheque is handed back");
        return await conn.InTransactionAsync(async tx =>
        {
            var c = await LockAsync(conn, tx, ctx, id);
            if (c.Status != "RECEIVED") throw DomainException.Conflict("CHEQUE_NOT_IN_HAND", "Only a cheque still in the office can be handed back");
            await conn.ExecuteAsync(
                "UPDATE cheque_inward SET status = 'RETURNED', bounce_reason = @reason, closed_by = @u, notes = coalesce(notes || ' · ', '') || 'Handed back: ' || @reason WHERE id = @id",
                new { id, reason = req.Reason.Trim(), u = ctx.UserId }, tx);
            await Audit.WriteAsync(conn, tx, ctx, "CHEQUE_RETURNED", "cheque", id.ToString(CultureInfo.InvariantCulture), new { c.ChequeNo, c.Amount, reason = req.Reason });
            return await GetAsync(conn, ctx, id, tx);
        });
    }
}

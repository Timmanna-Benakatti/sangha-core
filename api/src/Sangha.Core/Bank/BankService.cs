using System.Globalization;
using Dapper;
using Npgsql;
using Sangha.Core.Accounts;
using Sangha.Core.Common;
using Sangha.Core.Data;
using Sangha.Core.Ledger;

namespace Sangha.Core.Bank;

// ---- settings -------------------------------------------------------------------------------------------------

public sealed record BankSettingsView(string Mode, string Provider, string BankGl, string? BankGlName, string? AccountNo, string? Ifsc, string VanPrefix,
    decimal PerPaymentLimit, decimal DailyLimit, string HookSecret, string? ClientId, bool HasClientSecret, string? ApiBaseUrl,
    IReadOnlyList<string> Problems);
public sealed record BankSettingsInput(string Mode, string Provider, string BankGl, string? AccountNo, string? Ifsc, string VanPrefix,
    decimal PerPaymentLimit, decimal DailyLimit, string? ClientId, string? ClientSecret, string? ApiBaseUrl);

// ---- members' bank accounts ---------------------------------------------------------------------------------

public sealed record MemberBankAccount(long Id, long MemberId, string AccountNo, string Ifsc, string HolderName, string? BankName, string Status,
    string? NameAtBank, DateTime? VerifiedAt, bool IsPrimary, string AddedBy, DateTime AddedAt);
public sealed record MemberBankInput(string AccountNo, string Ifsc, string HolderName, string? BankName);
public sealed record MemberBankInfo(string Van, string? SanghaIfsc, IReadOnlyList<MemberBankAccount> Accounts);

// ---- payments ----------------------------------------------------------------------------------------------

public sealed record PaymentInput(long MemberId, long BankAccountId, decimal Amount, string Purpose, string? Narration, string IdempotencyKey);
public sealed record PaymentReject(string Reason);
public sealed record PaymentView(long Id, long MemberId, string MemberNo, string MemberName, string? MemberNameKn, string SbAccountNo, decimal SbBalance,
    string ToAccount, string ToIfsc, string ToName, string? ToBank, string BankAccountStatus, decimal Amount, string Purpose, string? Narration,
    string? Mode, string Status, string PreparedBy, long PreparedById, DateTime PreparedAt, string? ApprovedBy, DateTime? SentAt,
    string? BankRef, string? Utr, DateTime? FinishedAt, string? FailureReason, string? RejectedReason,
    long? VoucherId, string? VoucherNo, long? ReversalVoucherId, string? ReversalVoucherNo, bool ReversalPending);
public sealed record PaymentList(IReadOnlyList<PaymentView> Items, int ToApprove, int AtBank, int PaidToday, int Failed, decimal SentToday, decimal DailyLimit);

// ---- money in ------------------------------------------------------------------------------------------------

public sealed record InwardNotice(string Utr, string Van, decimal Amount, string Mode, string? PayerName, string? PayerAccount, string? PayerIfsc);
public sealed record InwardValidation(bool Valid, string? Reason, string? Name);
public sealed record InwardView(long Id, string Utr, string Van, decimal Amount, string Mode, string? PayerName, string? PayerAccount, string? PayerIfsc,
    DateTime ReceivedAt, long? MemberId, string? MemberNo, string? MemberName, string? MemberNameKn, string? SbAccountNo, string Status,
    long? VoucherId, string? VoucherNo, string? PlacedVoucherNo, string? PlacedBy, string? Note);
public sealed record InwardList(IReadOnlyList<InwardView> Items, int Unmatched, int Pending, decimal Today, decimal UnmatchedAmount);
public sealed record InwardPlace(long MemberId, string IdempotencyKey);
public sealed record InwardReturn(string Reason, string IdempotencyKey);
public sealed record SimulatedCredit(string Van, decimal Amount, string Mode, string? PayerName);
public sealed record SimulatedCreditResult(bool Accepted, string? Reason, InwardView? Credit);

// ---- statement -----------------------------------------------------------------------------------------------

public sealed record StatementLineView(long Id, DateOnly ValueDate, string Narration, string? Ref, decimal Debit, decimal Credit, string? MatchedKind,
    long? MatchedId, string? VoucherNo, string? MatchedBy, DateTime FetchedAt);
public sealed record StatementView(IReadOnlyList<StatementLineView> Items, decimal BookBalance, int Unmatched, decimal UnmatchedDebit, decimal UnmatchedCredit,
    int NotInStatement, decimal NotInStatementAmount, DateTime? LastFetched);
public sealed record StatementFetchResult(int Fetched, int Matched, int ChequesCleared, int Unmatched);
public sealed record StatementPost(string Gl, string IdempotencyKey);
public sealed record StatementIgnore(string Reason);

public sealed record BankSummary(string Mode, string Provider, int ToApprove, int AtBank, int Unmatched, int StatementOpen, decimal PerPaymentLimit);

/// <summary>
/// Payments to members' bank accounts and money from members through the sangha's current account at ICICI or Axis.
/// Money only moves between a member's savings and the bank: a payment leaves savings when the bank takes it (Dr savings, Cr bank)
/// and comes back if it fails; money in is credited to savings (Dr bank, Cr savings). Loans, FDs and RDs then work from savings
/// as they do for cash and cheques.
/// </summary>
public static class BankService
{
    public static readonly string[] Purposes = ["LOAN_AMOUNT", "FD_PAYOUT", "SAVINGS", "OTHER"];
    private const string UnidentifiedGl = "2409";
    public const string SystemUser = "system.bank";

    // ================================================================ settings

    private sealed record SettingsRow(string Mode, string Provider, string BankGl, string? BankGlName, string? AccountNo, string? Ifsc, string VanPrefix,
        decimal PerPaymentLimit, decimal DailyLimit, string HookSecret, string? ClientId, string? ClientSecret, string? ApiBaseUrl);

    private static Task<SettingsRow> RowAsync(NpgsqlConnection conn, NpgsqlTransaction? tx = null) =>
        conn.QuerySingleAsync<SettingsRow>(
            """
            SELECT s.mode AS "Mode", s.provider AS "Provider", s.bank_gl AS "BankGl", g.name_en AS "BankGlName", s.account_no AS "AccountNo", s.ifsc AS "Ifsc",
                   s.van_prefix AS "VanPrefix", s.per_payment_limit AS "PerPaymentLimit", s.daily_limit AS "DailyLimit", s.hook_secret AS "HookSecret",
                   s.client_id AS "ClientId", s.client_secret AS "ClientSecret", s.api_base_url AS "ApiBaseUrl"
              FROM bank_settings s LEFT JOIN gl_account g ON g.code = s.bank_gl WHERE s.id = 1
            """, transaction: tx);

    /// <summary>The connection the gateway needs, or null when the connection is off.</summary>
    public static async Task<BankConnection?> ConnectionAsync(NpgsqlConnection conn, NpgsqlTransaction? tx = null)
    {
        var s = await RowAsync(conn, tx);
        return s.Mode == "OFF" ? null : new BankConnection(s.Provider, s.Mode, s.AccountNo, s.Ifsc, s.ClientId, s.ClientSecret, s.ApiBaseUrl);
    }

    private static IReadOnlyList<string> ProblemsOf(SettingsRow s)
    {
        var p = new List<string>();
        if (s.Mode == "OFF") p.Add("The bank connection is off: payments and money in are not available.");
        if (string.IsNullOrWhiteSpace(s.AccountNo) || string.IsNullOrWhiteSpace(s.Ifsc)) p.Add($"Enter the sangha's {s.Provider} current account number and IFSC.");
        if (s.Mode == "SIMULATE") p.Add($"Simulation: the {s.Provider} replies are made up here and no money moves. Postings are real; use it with test data.");
        if (string.IsNullOrWhiteSpace(s.ClientId) || string.IsNullOrWhiteSpace(s.ClientSecret))
            p.Add($"For live payments {s.Provider} gives a client id and secret after onboarding, and its API specifications.");
        return p;
    }

    public static async Task<BankSettingsView> SettingsAsync(NpgsqlConnection conn, RequestContext ctx)
    {
        ctx.Require("settings.edit");
        var s = await RowAsync(conn);
        return new BankSettingsView(s.Mode, s.Provider, s.BankGl, s.BankGlName, s.AccountNo, s.Ifsc, s.VanPrefix, s.PerPaymentLimit, s.DailyLimit,
            s.HookSecret, s.ClientId, !string.IsNullOrEmpty(s.ClientSecret), s.ApiBaseUrl, ProblemsOf(s));
    }

    public static async Task<BankSettingsView> SaveSettingsAsync(NpgsqlConnection conn, RequestContext ctx, BankSettingsInput req)
    {
        ctx.Require("settings.edit");
        if (req.Mode is not ("OFF" or "SIMULATE" or "LIVE")) throw new DomainException("VALIDATION", "Choose off, simulation or live");
        if (req.Provider is not ("ICICI" or "AXIS")) throw new DomainException("VALIDATION", "Choose ICICI or Axis");
        if (req.Mode == "LIVE")
            throw new DomainException("BANK_NOT_READY", $"The live {req.Provider} connection is built once {req.Provider} shares its API specifications after onboarding. Use simulation until then.");
        var prefix = (req.VanPrefix ?? "").Trim().ToUpperInvariant();
        if (prefix.Length is < 3 or > 8 || !prefix.All(char.IsAsciiLetterOrDigit)) throw new DomainException("VALIDATION", "The virtual account prefix is 3 to 8 letters or digits, as the bank assigns");
        var account = string.IsNullOrWhiteSpace(req.AccountNo) ? null : req.AccountNo.Trim();
        if (account is not null && (account.Length is < 9 or > 18 || !account.All(char.IsAsciiDigit))) throw new DomainException("VALIDATION", "The current account number has 9 to 18 digits");
        var ifsc = string.IsNullOrWhiteSpace(req.Ifsc) ? null : req.Ifsc.Trim().ToUpperInvariant();
        if (ifsc is not null && !IfscOk(ifsc)) throw new DomainException("VALIDATION", "An IFSC has 11 characters: 4 letters, 0, then 6 letters or digits");
        if (req.PerPaymentLimit <= 0 || req.DailyLimit <= 0 || req.PerPaymentLimit > req.DailyLimit)
            throw new DomainException("VALIDATION", "Set the limits above zero, the daily limit at least the per-payment limit");
        if (!await conn.ExecuteScalarAsync<bool>("SELECT EXISTS (SELECT 1 FROM gl_account WHERE code = @c AND parent_code = '3200' AND is_active)", new { c = req.BankGl }))
            throw new DomainException("VALIDATION", "Choose one of the sangha's bank ledger accounts");
        await conn.InTransactionAsync(async tx =>
        {
            await conn.ExecuteAsync(
                """
                UPDATE bank_settings SET mode = @Mode, provider = @Provider, bank_gl = @BankGl, account_no = @account, ifsc = @ifsc, van_prefix = @prefix,
                       per_payment_limit = @PerPaymentLimit, daily_limit = @DailyLimit, client_id = @clientId,
                       client_secret = CASE WHEN @secret IS NULL THEN client_secret ELSE @secret END, api_base_url = @url,
                       updated_at = now(), updated_by = @u
                 WHERE id = 1
                """, new
                {
                    req.Mode, req.Provider, req.BankGl, account, ifsc, prefix, req.PerPaymentLimit, req.DailyLimit,
                    clientId = string.IsNullOrWhiteSpace(req.ClientId) ? null : req.ClientId.Trim(),
                    secret = string.IsNullOrWhiteSpace(req.ClientSecret) ? null : req.ClientSecret.Trim(),
                    url = string.IsNullOrWhiteSpace(req.ApiBaseUrl) ? null : req.ApiBaseUrl.Trim(), u = ctx.UserId,
                }, tx);
            await Audit.WriteAsync(conn, tx, ctx, "BANK_SETTINGS", "bank_settings", "1",
                new { req.Mode, req.Provider, req.BankGl, account, ifsc, prefix, req.PerPaymentLimit, req.DailyLimit });
            return 0;
        });
        return await SettingsAsync(conn, ctx);
    }

    private static bool IfscOk(string ifsc) =>
        ifsc.Length == 11 && ifsc[..4].All(char.IsAsciiLetterUpper) && ifsc[4] == '0' && ifsc[5..].All(char.IsAsciiLetterOrDigit);

    // ================================================================ members' bank accounts

    /// <summary>The member's virtual account number: the bank's prefix for the sangha and the member's id, 8 digits.</summary>
    public static string VanOf(string prefix, long memberId) => prefix + memberId.ToString("D8", CultureInfo.InvariantCulture);

    private const string AccountSelect = """
        SELECT b.id AS "Id", b.member_id AS "MemberId", b.account_no AS "AccountNo", b.ifsc AS "Ifsc", b.holder_name AS "HolderName", b.bank_name AS "BankName",
               b.status AS "Status", b.name_at_bank AS "NameAtBank", b.verified_at AS "VerifiedAt", b.is_primary AS "IsPrimary", u.full_name AS "AddedBy",
               b.added_at AS "AddedAt"
          FROM member_bank_account b JOIN app_user u ON u.id = b.added_by
        """;

    public static async Task<MemberBankInfo> MemberBankAsync(NpgsqlConnection conn, RequestContext ctx, long memberId)
    {
        ctx.Require("member.view");
        var s = await RowAsync(conn);
        var accounts = (await conn.QueryAsync<MemberBankAccount>(AccountSelect + " WHERE b.member_id = @memberId AND b.status <> 'REMOVED' ORDER BY b.is_primary DESC, b.id DESC",
            new { memberId })).ToList();
        return new MemberBankInfo(VanOf(s.VanPrefix, memberId), s.Ifsc, accounts);
    }

    public static async Task<MemberBankAccount> AddBankAccountAsync(NpgsqlConnection conn, RequestContext ctx, long memberId, MemberBankInput req)
    {
        ctx.Require("txn.post");
        var account = (req.AccountNo ?? "").Trim().Replace(" ", "");
        if (account.Length is < 9 or > 18 || !account.All(char.IsAsciiDigit)) throw new DomainException("VALIDATION", "A bank account number has 9 to 18 digits");
        var ifsc = (req.Ifsc ?? "").Trim().ToUpperInvariant();
        if (!IfscOk(ifsc)) throw new DomainException("VALIDATION", "An IFSC has 11 characters: 4 letters, 0, then 6 letters or digits (it is on the cheque book)");
        if (string.IsNullOrWhiteSpace(req.HolderName)) throw new DomainException("VALIDATION", "Enter the name on the bank account");
        return await conn.InTransactionAsync(async tx =>
        {
            var status = await conn.ExecuteScalarAsync<string?>("SELECT status FROM member WHERE id = @memberId", new { memberId }, tx) ?? throw DomainException.NotFound("Member");
            if (status != "ACTIVE") throw new DomainException("MEMBER_NOT_ACTIVE", "This member is not active");
            var first = !await conn.ExecuteScalarAsync<bool>("SELECT EXISTS (SELECT 1 FROM member_bank_account WHERE member_id = @memberId AND status <> 'REMOVED')", new { memberId }, tx);
            long id;
            try
            {
                id = await conn.ExecuteScalarAsync<long>(
                    """
                    INSERT INTO member_bank_account (member_id, account_no, ifsc, holder_name, bank_name, is_primary, added_by)
                    VALUES (@memberId, @account, @ifsc, @name, @bank, @first, @u) RETURNING id
                    """, new { memberId, account, ifsc, name = req.HolderName.Trim(), bank = string.IsNullOrWhiteSpace(req.BankName) ? null : req.BankName.Trim(), first, u = ctx.UserId }, tx);
            }
            catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UniqueViolation)
            {
                throw DomainException.Conflict("BANK_ACCOUNT_EXISTS", "This bank account is already added for the member");
            }
            await Audit.WriteAsync(conn, tx, ctx, "BANK_ACCOUNT_ADDED", "member", memberId.ToString(CultureInfo.InvariantCulture), new { account = "xxxx" + account[^4..], ifsc });
            return await conn.QuerySingleAsync<MemberBankAccount>(AccountSelect + " WHERE b.id = @id", new { id }, tx);
        });
    }

    /// <summary>Penny drop: asks the bank whether the account exists and in whose name. A name that does not match is shown, not hidden.</summary>
    public static async Task<MemberBankAccount> VerifyBankAccountAsync(NpgsqlConnection conn, RequestContext ctx, IBankGateway gateway, long id, CancellationToken ct)
    {
        ctx.Require("txn.post");
        var c = await ConnectionAsync(conn) ?? throw new DomainException("BANK_OFF", "The bank connection is off; switch it on in Settings");
        var a = await conn.QuerySingleOrDefaultAsync<MemberBankAccount>(AccountSelect + " WHERE b.id = @id AND b.status <> 'REMOVED'", new { id })
                ?? throw DomainException.NotFound("Bank account");
        var check = await gateway.VerifyAccountAsync(c, a.AccountNo, a.Ifsc, a.HolderName, ct);
        var status = check.Status == "INVALID" ? "INVALID" : NamesMatch(a.HolderName, check.NameAtBank) ? "VERIFIED" : "MISMATCH";
        await conn.InTransactionAsync(async tx =>
        {
            await conn.ExecuteAsync("UPDATE member_bank_account SET status = @status, name_at_bank = @name, verified_at = now(), verify_ref = @r WHERE id = @id",
                new { id, status, name = check.NameAtBank, r = check.Reference }, tx);
            await Audit.WriteAsync(conn, tx, ctx, "BANK_ACCOUNT_VERIFIED", "member", a.MemberId.ToString(CultureInfo.InvariantCulture),
                new { account = "xxxx" + a.AccountNo[^4..], status, nameAtBank = check.NameAtBank });
            return 0;
        });
        return await conn.QuerySingleAsync<MemberBankAccount>(AccountSelect + " WHERE b.id = @id", new { id });
    }

    /// <summary>Same words in any order, ignoring case, dots and initials' spacing ("Ramesh K Naik" = "NAIK RAMESH K").</summary>
    public static bool NamesMatch(string given, string? atBank)
    {
        if (string.IsNullOrWhiteSpace(atBank)) return false;
        static string[] Words(string s) => s.ToUpperInvariant().Replace('.', ' ').Split(' ', StringSplitOptions.RemoveEmptyEntries).Order().ToArray();
        return Words(given).SequenceEqual(Words(atBank));
    }

    /// <summary>A name the bank shows differently (initials, spelling) can be accepted by a manager who has seen the passbook.</summary>
    public static async Task<MemberBankAccount> AcceptNameAsync(NpgsqlConnection conn, RequestContext ctx, long id)
    {
        ctx.Require("txn.approve");
        return await conn.InTransactionAsync(async tx =>
        {
            var a = await conn.QuerySingleOrDefaultAsync<MemberBankAccount>(AccountSelect + " WHERE b.id = @id FOR UPDATE OF b", new { id }, tx) ?? throw DomainException.NotFound("Bank account");
            if (a.Status != "MISMATCH") throw DomainException.Conflict("NOT_MISMATCH", "Only an account whose name differs at the bank can be accepted");
            await conn.ExecuteAsync("UPDATE member_bank_account SET status = 'VERIFIED' WHERE id = @id", new { id }, tx);
            await Audit.WriteAsync(conn, tx, ctx, "BANK_ACCOUNT_NAME_ACCEPTED", "member", a.MemberId.ToString(CultureInfo.InvariantCulture),
                new { account = "xxxx" + a.AccountNo[^4..], given = a.HolderName, atBank = a.NameAtBank });
            return await conn.QuerySingleAsync<MemberBankAccount>(AccountSelect + " WHERE b.id = @id", new { id }, tx);
        });
    }

    public static async Task PrimaryAsync(NpgsqlConnection conn, RequestContext ctx, long id)
    {
        ctx.Require("txn.post");
        await conn.InTransactionAsync(async tx =>
        {
            var memberId = await conn.ExecuteScalarAsync<long?>("SELECT member_id FROM member_bank_account WHERE id = @id AND status <> 'REMOVED'", new { id }, tx)
                           ?? throw DomainException.NotFound("Bank account");
            return await conn.ExecuteAsync("UPDATE member_bank_account SET is_primary = (id = @id) WHERE member_id = @memberId AND status <> 'REMOVED'", new { id, memberId }, tx);
        });
    }

    public static async Task RemoveAsync(NpgsqlConnection conn, RequestContext ctx, long id)
    {
        ctx.Require("txn.post");
        await conn.InTransactionAsync(async tx =>
        {
            var a = await conn.QuerySingleOrDefaultAsync<MemberBankAccount>(AccountSelect + " WHERE b.id = @id AND b.status <> 'REMOVED'", new { id }, tx) ?? throw DomainException.NotFound("Bank account");
            if (await conn.ExecuteScalarAsync<bool>("SELECT EXISTS (SELECT 1 FROM bank_payment WHERE bank_account_id = @id AND status IN ('PREPARED', 'SENT'))", new { id }, tx))
                throw DomainException.Conflict("BANK_ACCOUNT_IN_USE", "A payment to this account is still open; finish or cancel it first");
            await conn.ExecuteAsync("UPDATE member_bank_account SET status = 'REMOVED', is_primary = false WHERE id = @id", new { id }, tx);
            await Audit.WriteAsync(conn, tx, ctx, "BANK_ACCOUNT_REMOVED", "member", a.MemberId.ToString(CultureInfo.InvariantCulture), new { account = "xxxx" + a.AccountNo[^4..] });
            return 0;
        });
    }

    // ================================================================ payments out

    private const string PaymentSelect = """
        SELECT p.id AS "Id", p.member_id AS "MemberId", m.member_no AS "MemberNo", m.name_en AS "MemberName", m.name_kn AS "MemberNameKn",
               sb.account_no AS "SbAccountNo", coalesce(ab.balance, 0) AS "SbBalance",
               b.account_no AS "ToAccount", b.ifsc AS "ToIfsc", coalesce(b.name_at_bank, b.holder_name) AS "ToName", b.bank_name AS "ToBank", b.status AS "BankAccountStatus",
               p.amount AS "Amount", p.purpose AS "Purpose", p.narration AS "Narration", p.mode AS "Mode", p.status AS "Status",
               pu.full_name AS "PreparedBy", p.prepared_by AS "PreparedById", p.prepared_at AS "PreparedAt", au.full_name AS "ApprovedBy", p.sent_at AS "SentAt",
               p.bank_ref AS "BankRef", p.utr AS "Utr", p.finished_at AS "FinishedAt", p.failure_reason AS "FailureReason", p.rejected_reason AS "RejectedReason",
               p.voucher_id AS "VoucherId", v.voucher_no AS "VoucherNo", p.reversal_voucher_id AS "ReversalVoucherId", rv.voucher_no AS "ReversalVoucherNo",
               p.reversal_pending AS "ReversalPending"
          FROM bank_payment p
          JOIN member m ON m.id = p.member_id
          JOIN sub_account sb ON sb.id = p.sb_sub_account_id
          LEFT JOIN account_balance ab ON ab.sub_account_id = sb.id
          JOIN member_bank_account b ON b.id = p.bank_account_id
          JOIN app_user pu ON pu.id = p.prepared_by
          LEFT JOIN app_user au ON au.id = p.approved_by
          LEFT JOIN voucher v ON v.id = p.voucher_id
          LEFT JOIN voucher rv ON rv.id = p.reversal_voucher_id
        """;

    public static async Task<PaymentView> PaymentAsync(NpgsqlConnection conn, long id, NpgsqlTransaction? tx = null) =>
        await conn.QuerySingleOrDefaultAsync<PaymentView>(PaymentSelect + " WHERE p.id = @id", new { id }, tx) ?? throw DomainException.NotFound("Payment");

    public static async Task<PaymentList> PaymentsAsync(NpgsqlConnection conn, RequestContext ctx, string? status, long? memberId)
    {
        ctx.Require("member.view");
        var st = string.IsNullOrWhiteSpace(status) ? null : status.ToUpperInvariant();
        var items = (await conn.QueryAsync<PaymentView>(PaymentSelect + """
             WHERE p.branch_id = @b
               AND (@st::text IS NULL OR p.status = @st OR (@st = 'OPEN' AND p.status IN ('PREPARED', 'SENT'))
                    OR (@st = 'PROBLEM' AND (p.status IN ('FAILED', 'RETURNED') OR p.reversal_pending)))
               AND (@memberId::bigint IS NULL OR p.member_id = @memberId)
             ORDER BY CASE p.status WHEN 'PREPARED' THEN 0 WHEN 'SENT' THEN 1 ELSE 2 END, p.id DESC LIMIT 300
            """, new { b = ctx.BranchId, st, memberId })).ToList();
        var s = await RowAsync(conn);
        var k = await conn.QuerySingleAsync<(int ToApprove, int AtBank, int PaidToday, int Failed, decimal SentToday)>(
            """
            SELECT count(*) FILTER (WHERE status = 'PREPARED')::int, count(*) FILTER (WHERE status = 'SENT')::int,
                   count(*) FILTER (WHERE status = 'PAID' AND finished_at::date = now()::date)::int,
                   count(*) FILTER (WHERE status IN ('FAILED', 'RETURNED') AND finished_at > now() - interval '7 days')::int,
                   coalesce(sum(amount) FILTER (WHERE status IN ('SENT', 'PAID') AND sent_at::date = now()::date), 0)
              FROM bank_payment WHERE branch_id = @b
            """, new { b = ctx.BranchId });
        return new PaymentList(items, k.ToApprove, k.AtBank, k.PaidToday, k.Failed, k.SentToday, s.DailyLimit);
    }

    private sealed record SavingsRow(long Id, string AccountNo, string ControlGl, short BranchId, string Status, decimal Balance, string Rules);

    private static async Task<SavingsRow?> SavingsAsync(NpgsqlConnection conn, NpgsqlTransaction? tx, long memberId) =>
        await conn.QuerySingleOrDefaultAsync<SavingsRow>(
            """
            SELECT s.id AS "Id", s.account_no AS "AccountNo", s.control_gl_code AS "ControlGl", s.branch_id AS "BranchId", s.status AS "Status",
                   coalesce(ab.balance, 0) AS "Balance", p.rules::text AS "Rules"
              FROM sub_account s JOIN product p ON p.id = s.product_id LEFT JOIN account_balance ab ON ab.sub_account_id = s.id
             WHERE s.member_id = @memberId AND p.kind = 'SAVINGS' AND s.status <> 'CLOSED' ORDER BY s.id LIMIT 1
            """, new { memberId }, tx);

    private static void EnsureCanPay(SavingsRow sb, decimal amount)
    {
        if (sb.Status != "ACTIVE") throw new DomainException("ACCOUNT_" + sb.Status, $"The savings account {sb.AccountNo} is {sb.Status.ToLowerInvariant()}");
        var min = SavingsRules.Parse(sb.Rules).MinBalance;
        if (sb.Balance - amount < min)
            throw new DomainException("MIN_BALANCE", $"Savings {sb.AccountNo} has {sb.Balance:0.00}; paying {amount:0.00} would leave less than the minimum balance of {min:0.00}");
    }

    /// <summary>The clerk prepares a payment from the member's savings to their own verified bank account. Nothing is posted yet.</summary>
    public static async Task<PaymentView> PrepareAsync(NpgsqlConnection conn, RequestContext ctx, PaymentInput req)
    {
        ctx.Require("txn.post");
        if (string.IsNullOrWhiteSpace(req.IdempotencyKey)) throw new DomainException("VALIDATION", "idempotencyKey is required");
        if (!Purposes.Contains(req.Purpose)) throw new DomainException("VALIDATION", "Choose what the payment is for");
        if (req.Amount <= 0 || decimal.Round(req.Amount, 2) != req.Amount) throw new DomainException("INVALID_AMOUNT", "Enter an amount above zero with at most two decimals");
        var existing = await conn.ExecuteScalarAsync<long?>("SELECT id FROM bank_payment WHERE idempotency_key = @k", new { k = req.IdempotencyKey });
        if (existing is { } done) return await PaymentAsync(conn, done);
        return await conn.InTransactionAsync(async tx =>
        {
            var s = await RowAsync(conn, tx);
            if (s.Mode == "OFF") throw new DomainException("BANK_OFF", "The bank connection is off; switch it on in Settings");
            if (req.Amount > s.PerPaymentLimit) throw new DomainException("OVER_LIMIT", $"One payment can be at most {s.PerPaymentLimit:0.00}, as the board set");
            var memberStatus = await conn.ExecuteScalarAsync<string?>("SELECT status FROM member WHERE id = @id", new { id = req.MemberId }, tx) ?? throw DomainException.NotFound("Member");
            if (memberStatus != "ACTIVE") throw new DomainException("MEMBER_NOT_ACTIVE", "This member is not active");
            var account = await conn.QuerySingleOrDefaultAsync<MemberBankAccount>(AccountSelect + " WHERE b.id = @id AND b.member_id = @m AND b.status <> 'REMOVED'",
                new { id = req.BankAccountId, m = req.MemberId }, tx) ?? throw DomainException.NotFound("Bank account");
            if (account.Status != "VERIFIED")
                throw new DomainException("BANK_ACCOUNT_NOT_VERIFIED", "Payments go only to a verified bank account: verify it first (penny drop)");
            var sb = await SavingsAsync(conn, tx, req.MemberId) ?? throw new DomainException("NO_SAVINGS", "Payments are made from the member's savings account; open one first");
            if (sb.BranchId != ctx.BranchId) throw new DomainException("OTHER_BRANCH_ACCOUNT", "The member's savings account is at another branch");
            EnsureCanPay(sb, req.Amount);
            var id = await conn.ExecuteScalarAsync<long>(
                """
                INSERT INTO bank_payment (branch_id, member_id, sb_sub_account_id, bank_account_id, amount, purpose, narration, prepared_by, idempotency_key)
                VALUES (@b, @m, @sb, @acct, @Amount, @Purpose, @narration, @u, @key) RETURNING id
                """, new
                {
                    b = ctx.BranchId, m = req.MemberId, sb = sb.Id, acct = account.Id, req.Amount, req.Purpose,
                    narration = string.IsNullOrWhiteSpace(req.Narration) ? null : req.Narration.Trim(), u = ctx.UserId, key = req.IdempotencyKey,
                }, tx);
            await Audit.WriteAsync(conn, tx, ctx, "BANK_PAYMENT_PREPARED", "bank_payment", id.ToString(CultureInfo.InvariantCulture),
                new { sb.AccountNo, req.Amount, req.Purpose, to = "xxxx" + account.AccountNo[^4..] });
            return await PaymentAsync(conn, id, tx);
        });
    }

    /// <summary>
    /// A second person approves; the money leaves savings (Dr savings, Cr bank) and the payment goes to the bank.
    /// If the bank refuses it at once, the posting is reversed and the payment shows why.
    /// </summary>
    public static async Task<PaymentView> ApproveAsync(NpgsqlConnection conn, RequestContext ctx, IBankGateway gateway, long id, CancellationToken ct)
    {
        ctx.Require("txn.approve");
        var c = await ConnectionAsync(conn) ?? throw new DomainException("BANK_OFF", "The bank connection is off; switch it on in Settings");
        var p = await conn.InTransactionAsync(async tx =>
        {
            await conn.ExecuteAsync("SELECT 1 FROM bank_payment WHERE id = @id AND branch_id = @b FOR UPDATE", new { id, b = ctx.BranchId }, tx);
            var p = await PaymentAsync(conn, id, tx);
            if (p.Status != "PREPARED") throw DomainException.Conflict("PAYMENT_NOT_PREPARED", "Only a payment waiting for approval can be approved");
            if (p.PreparedById == ctx.UserId) throw DomainException.Conflict("SAME_PERSON", "Someone other than the person who prepared it must approve a payment");
            if (p.BankAccountStatus != "VERIFIED") throw new DomainException("BANK_ACCOUNT_NOT_VERIFIED", "The member's bank account is no longer verified");
            var s = await RowAsync(conn, tx);
            var sentToday = await conn.ExecuteScalarAsync<decimal>(
                "SELECT coalesce(sum(amount), 0) FROM bank_payment WHERE status IN ('SENT', 'PAID') AND sent_at::date = now()::date", transaction: tx);
            if (sentToday + p.Amount > s.DailyLimit)
                throw new DomainException("OVER_DAILY_LIMIT", $"Today's payments would reach {sentToday + p.Amount:0.00}; the board's daily limit is {s.DailyLimit:0.00}");
            var sb = await SavingsAsync(conn, tx, p.MemberId) ?? throw new DomainException("NO_SAVINGS", "The member has no savings account");
            EnsureCanPay(sb, p.Amount);
            var day = await LedgerService.OpenDayAsync(conn, tx, ctx.BranchId);
            var v = await LedgerService.PostAsync(conn, tx, ctx.BranchId, day, VoucherTypes.Payment, "BANK_PAY_OUT",
                $"Paid to {p.ToName}'s bank account xxxx{p.ToAccount[^4..]} ({p.ToIfsc}) through {s.Provider}: {PurposeWords(p.Purpose)}{(p.Narration is null ? "" : ", " + p.Narration)}",
                $"bankpay:{id}", ctx.UserId,
                [PostingLine.Dr(sb.ControlGl, p.Amount, sb.AccountNo), PostingLine.Cr(s.BankGl, p.Amount)]);
            await conn.ExecuteAsync(
                "UPDATE bank_payment SET status = 'SENT', approved_by = @u, sent_at = now(), sent_on = @day, voucher_id = @v WHERE id = @id",
                new { id, u = ctx.UserId, day, v = v.Id }, tx);
            await Audit.WriteAsync(conn, tx, ctx, "BANK_PAYMENT_SENT", "voucher", v.VoucherNo, new { payment = id, p.SbAccountNo, p.Amount });
            return await PaymentAsync(conn, id, tx);
        });

        // The bank call is made after the money is booked out: if the answer is lost, the status check finds it
        SendResult sent;
        try
        {
            sent = await gateway.SendAsync(c, new PaymentOrder(id, $"SGP{id:D10}", p.Amount, p.ToAccount, p.ToIfsc, p.ToName, p.Narration ?? PurposeWords(p.Purpose)), ct);
        }
        catch (DomainException) { throw; }
        catch (Exception ex)
        {
            await conn.ExecuteAsync("UPDATE bank_payment SET failure_reason = @r WHERE id = @id", new { id, r = "No answer from the bank yet: " + Cut(ex.Message, 150) });
            return await PaymentAsync(conn, id);
        }
        if (sent.Accepted)
        {
            await conn.ExecuteAsync("UPDATE bank_payment SET bank_ref = @r, mode = @m WHERE id = @id", new { id, r = sent.BankRef, m = sent.Mode });
            return await PaymentAsync(conn, id);
        }
        await FinishAsync(conn, id, "FAILED", null, sent.Mode, sent.Reason ?? "Refused by the bank", ctx.UserId);
        return await PaymentAsync(conn, id);
    }

    public static async Task<PaymentView> RejectAsync(NpgsqlConnection conn, RequestContext ctx, long id, PaymentReject req)
    {
        ctx.Require("txn.approve");
        if (string.IsNullOrWhiteSpace(req.Reason)) throw new DomainException("VALIDATION", "Write why the payment is not approved");
        return await CloseUnsentAsync(conn, ctx, id, "REJECTED", req.Reason.Trim(), "BANK_PAYMENT_REJECTED");
    }

    public static async Task<PaymentView> CancelAsync(NpgsqlConnection conn, RequestContext ctx, long id)
    {
        ctx.Require("txn.post");
        return await CloseUnsentAsync(conn, ctx, id, "CANCELLED", null, "BANK_PAYMENT_CANCELLED");
    }

    private static async Task<PaymentView> CloseUnsentAsync(NpgsqlConnection conn, RequestContext ctx, long id, string status, string? reason, string action) =>
        await conn.InTransactionAsync(async tx =>
        {
            await conn.ExecuteAsync("SELECT 1 FROM bank_payment WHERE id = @id AND branch_id = @b FOR UPDATE", new { id, b = ctx.BranchId }, tx);
            var p = await PaymentAsync(conn, id, tx);
            if (p.Status != "PREPARED") throw DomainException.Conflict("PAYMENT_NOT_PREPARED", "Only a payment not yet sent can be stopped");
            if (status == "CANCELLED" && p.PreparedById != ctx.UserId && !ctx.Can("txn.approve"))
                throw DomainException.Forbidden("Only the person who prepared it, or a manager, can cancel this payment");
            await conn.ExecuteAsync("UPDATE bank_payment SET status = @status, rejected_reason = @reason, approved_by = @u, finished_at = now() WHERE id = @id",
                new { id, status, reason, u = ctx.UserId }, tx);
            await Audit.WriteAsync(conn, tx, ctx, action, "bank_payment", id.ToString(CultureInfo.InvariantCulture), new { p.Amount, p.SbAccountNo, reason });
            return await PaymentAsync(conn, id, tx);
        });

    /// <summary>Paid, or failed / returned: a failure puts the money back in savings (Dr bank, Cr savings), now or when the day next opens.</summary>
    private static async Task FinishAsync(NpgsqlConnection conn, long id, string status, string? utr, string? mode, string? reason, long userId) =>
        await conn.InTransactionAsync(async tx =>
        {
            await conn.ExecuteAsync("SELECT 1 FROM bank_payment WHERE id = @id FOR UPDATE", new { id }, tx);
            var p = await PaymentAsync(conn, id, tx);
            if (p.Status != "SENT") return 0;
            await conn.ExecuteAsync(
                "UPDATE bank_payment SET status = @status, utr = coalesce(@utr, utr), mode = coalesce(@mode, mode), failure_reason = @reason, finished_at = now(), reversal_pending = @back WHERE id = @id",
                new { id, status, utr, mode, reason, back = status != "PAID" }, tx);
            if (status != "PAID") await ReverseAsync(conn, tx, id, userId);
            return 0;
        });

    private static async Task ReverseAsync(NpgsqlConnection conn, NpgsqlTransaction tx, long id, long userId)
    {
        var row = await conn.QuerySingleAsync<(short BranchId, string SbAccountNo, string SbGl, decimal Amount, string? Reason, bool Pending, string Status)>(
            """
            SELECT p.branch_id, sb.account_no, sb.control_gl_code, p.amount, p.failure_reason, p.reversal_pending, p.status
              FROM bank_payment p JOIN sub_account sb ON sb.id = p.sb_sub_account_id WHERE p.id = @id
            """, new { id }, tx);
        if (!row.Pending) return;
        var day = await conn.QuerySingleOrDefaultAsync<DateOnly?>(
            "SELECT business_date FROM business_day WHERE branch_id = @b AND state = 'OPEN'", new { b = row.BranchId }, tx);
        if (day is null) return; // the day is closed: put back when it next opens
        var s = await RowAsync(conn, tx);
        var v = await LedgerService.PostAsync(conn, tx, row.BranchId, day.Value, VoucherTypes.Receipt, "BANK_PAY_BACK",
            $"Bank payment {(row.Status == "RETURNED" ? "returned" : "failed")}, money back to {row.SbAccountNo}: {row.Reason}",
            $"bankpayback:{id}", userId, [PostingLine.Dr(s.BankGl, row.Amount), PostingLine.Cr(row.SbGl, row.Amount, row.SbAccountNo)]);
        await conn.ExecuteAsync("UPDATE bank_payment SET reversal_voucher_id = @v, reversal_pending = false WHERE id = @id", new { id, v = v.Id }, tx);
        await Audit.WriteAsync(conn, tx, userId, row.BranchId, "BANK_PAYMENT_REVERSED", "voucher", v.VoucherNo, new { payment = id, row.Amount, row.SbAccountNo, row.Reason });
    }

    /// <summary>
    /// Asks the bank about every payment still out, and finishes what has settled. Also puts back failed payments and posts
    /// money that came in while the day was closed. Run by the background job and by "Check with the bank".
    /// </summary>
    public static async Task<(int Paid, int Failed, int Posted)> RefreshAsync(NpgsqlConnection conn, IBankGateway gateway, CancellationToken ct)
    {
        var c = await ConnectionAsync(conn);
        if (c is null) return (0, 0, 0);
        var system = await SystemUserAsync(conn);
        int paid = 0, failed = 0;
        var open = await conn.QueryAsync<(long Id, string? BankRef, string ToAccount, DateTime SentAt)>(
            """
            SELECT p.id, p.bank_ref, b.account_no, p.sent_at FROM bank_payment p JOIN member_bank_account b ON b.id = p.bank_account_id
             WHERE p.status = 'SENT' AND p.bank_ref IS NOT NULL ORDER BY p.id LIMIT 200
            """);
        foreach (var o in open)
        {
            var st = await gateway.StatusAsync(c, o.BankRef!, o.ToAccount, new DateTimeOffset(DateTime.SpecifyKind(o.SentAt, DateTimeKind.Utc)), ct);
            if (st.Status == "PENDING") continue;
            await FinishAsync(conn, o.Id, st.Status, st.Utr, st.Mode, st.Reason, system);
            if (st.Status == "PAID") paid++; else failed++;
        }
        foreach (var id in await conn.QueryAsync<long>("SELECT id FROM bank_payment WHERE reversal_pending ORDER BY id"))
            await conn.InTransactionAsync(async tx => { await ReverseAsync(conn, tx, id, system); return 0; });
        var posted = 0;
        foreach (var id in await conn.QueryAsync<long>("SELECT id FROM bank_inward WHERE status = 'PENDING' ORDER BY id"))
            if (await PostInwardAsync(conn, id, system)) posted++;
        return (paid, failed, posted);
    }

    /// <summary>The maker of vouchers posted from the bank's replies: disabled, no password, no branch role, so nobody can sign in as it.</summary>
    private static async Task<long> SystemUserAsync(NpgsqlConnection conn, NpgsqlTransaction? tx = null) =>
        await conn.ExecuteScalarAsync<long?>("SELECT id FROM app_user WHERE username = @u", new { u = SystemUser }, tx)
        ?? await conn.ExecuteScalarAsync<long>(
            """
            INSERT INTO app_user (username, full_name, password_hash, preferred_lang, status) VALUES (@u, 'Bank (automatic)', '!', 'en', 'DISABLED')
            ON CONFLICT (username) DO UPDATE SET status = 'DISABLED' RETURNING id
            """, new { u = SystemUser }, tx);

    private static string PurposeWords(string purpose) => purpose switch
    {
        "LOAN_AMOUNT" => "loan amount",
        "FD_PAYOUT" => "deposit payout",
        "SAVINGS" => "from savings",
        _ => "payment",
    };

    private static string Cut(string s, int max) => s.Length > max ? s[..max] : s;

    // ================================================================ money in

    private const string InwardSelect = """
        SELECT i.id AS "Id", i.utr AS "Utr", i.van AS "Van", i.amount AS "Amount", i.mode AS "Mode", i.payer_name AS "PayerName",
               i.payer_account AS "PayerAccount", i.payer_ifsc AS "PayerIfsc", i.received_at AS "ReceivedAt", i.member_id AS "MemberId",
               m.member_no AS "MemberNo", m.name_en AS "MemberName", m.name_kn AS "MemberNameKn", sb.account_no AS "SbAccountNo", i.status AS "Status",
               i.voucher_id AS "VoucherId", v.voucher_no AS "VoucherNo", pv.voucher_no AS "PlacedVoucherNo", pu.full_name AS "PlacedBy", i.note AS "Note"
          FROM bank_inward i
          LEFT JOIN member m ON m.id = i.member_id
          LEFT JOIN sub_account sb ON sb.id = i.sb_sub_account_id
          LEFT JOIN voucher v ON v.id = i.voucher_id
          LEFT JOIN voucher pv ON pv.id = i.placed_voucher_id
          LEFT JOIN app_user pu ON pu.id = i.placed_by
        """;

    public static async Task<InwardView> InwardAsync(NpgsqlConnection conn, long id, NpgsqlTransaction? tx = null) =>
        await conn.QuerySingleOrDefaultAsync<InwardView>(InwardSelect + " WHERE i.id = @id", new { id }, tx) ?? throw DomainException.NotFound("Credit");

    public static async Task<InwardList> InwardListAsync(NpgsqlConnection conn, RequestContext ctx, string? status)
    {
        ctx.Require("member.view");
        var st = string.IsNullOrWhiteSpace(status) ? null : status.ToUpperInvariant();
        var items = (await conn.QueryAsync<InwardView>(InwardSelect + """
             WHERE (@st::text IS NULL OR i.status = @st)
             ORDER BY CASE i.status WHEN 'UNMATCHED' THEN 0 WHEN 'PENDING' THEN 1 ELSE 2 END, i.id DESC LIMIT 300
            """, new { st })).ToList();
        var k = await conn.QuerySingleAsync<(int Unmatched, int Pending, decimal Today, decimal UnmatchedAmount)>(
            """
            SELECT count(*) FILTER (WHERE status = 'UNMATCHED')::int, count(*) FILTER (WHERE status = 'PENDING')::int,
                   coalesce(sum(amount) FILTER (WHERE received_at::date = now()::date), 0), coalesce(sum(amount) FILTER (WHERE status = 'UNMATCHED'), 0)
              FROM bank_inward
            """);
        return new InwardList(items, k.Unmatched, k.Pending, k.Today, k.UnmatchedAmount);
    }

    private sealed record VanTarget(long MemberId, string Status, string Name, long? SbId, string? SbStatus, short? SbBranch);

    private static async Task<VanTarget?> TargetAsync(NpgsqlConnection conn, NpgsqlTransaction? tx, string van)
    {
        var s = await RowAsync(conn, tx);
        var v = (van ?? "").Trim().ToUpperInvariant();
        if (!v.StartsWith(s.VanPrefix, StringComparison.Ordinal) || !long.TryParse(v[s.VanPrefix.Length..], NumberStyles.None, CultureInfo.InvariantCulture, out var memberId)
            || VanOf(s.VanPrefix, memberId) != v)
            return null;
        return await conn.QuerySingleOrDefaultAsync<VanTarget>(
            """
            SELECT m.id AS "MemberId", m.status AS "Status", m.name_en AS "Name", sb.id AS "SbId", sb.status AS "SbStatus", sb.branch_id AS "SbBranch"
              FROM member m
              LEFT JOIN LATERAL (SELECT s.id, s.status, s.branch_id FROM sub_account s JOIN product p ON p.id = s.product_id
                                  WHERE s.member_id = m.id AND p.kind = 'SAVINGS' AND s.status <> 'CLOSED' ORDER BY s.id LIMIT 1) sb ON true
             WHERE m.id = @memberId
            """, new { memberId }, tx);
    }

    /// <summary>The bank asks before crediting: is this virtual account number one of ours, and can it take money? A "no" sends the money back.</summary>
    public static async Task<InwardValidation> ValidateAsync(NpgsqlConnection conn, string van, decimal amount)
    {
        if (amount <= 0) return new InwardValidation(false, "Amount must be above zero", null);
        var t = await TargetAsync(conn, null, van);
        if (t is null) return new InwardValidation(false, "Unknown account number", null);
        if (t.Status != "ACTIVE") return new InwardValidation(false, "Account closed", null);
        if (t.SbId is null || t.SbStatus != "ACTIVE") return new InwardValidation(false, "Account not open for credits", null);
        return new InwardValidation(true, null, t.Name);
    }

    /// <summary>
    /// The bank says money came in. Recorded once per UTR; credited to the member's savings (Dr bank, Cr savings), or to
    /// unidentified receipts when the number is not one of ours. When the day is closed it waits and is posted when it opens.
    /// </summary>
    public static async Task<InwardView> CreditAsync(NpgsqlConnection conn, InwardNotice n)
    {
        if (string.IsNullOrWhiteSpace(n.Utr) || n.Amount <= 0) throw new DomainException("VALIDATION", "A credit needs its UTR and an amount");
        var utr = n.Utr.Trim().ToUpperInvariant();
        var id = await conn.InTransactionAsync(async tx =>
        {
            var existing = await conn.ExecuteScalarAsync<long?>("SELECT id FROM bank_inward WHERE utr = @utr", new { utr }, tx);
            if (existing is { } e) return e;
            var t = await TargetAsync(conn, tx, n.Van);
            var ok = t is { Status: "ACTIVE", SbStatus: "ACTIVE" };
            var head = await conn.ExecuteScalarAsync<short>("SELECT id FROM branch WHERE status = 'ACTIVE' ORDER BY is_head_office DESC, id LIMIT 1", transaction: tx);
            var newId = await conn.ExecuteScalarAsync<long>(
                """
                INSERT INTO bank_inward (utr, van, amount, mode, payer_name, payer_account, payer_ifsc, member_id, sb_sub_account_id, branch_id, status)
                VALUES (@utr, @van, @Amount, @mode, @PayerName, @PayerAccount, @PayerIfsc, @member, @sb, @branch, 'PENDING') RETURNING id
                """, new
                {
                    utr, van = (n.Van ?? "").Trim().ToUpperInvariant(), n.Amount, mode = (n.Mode ?? "NEFT").ToUpperInvariant(), n.PayerName, n.PayerAccount, n.PayerIfsc,
                    member = ok ? t!.MemberId : (long?)null, sb = ok ? t!.SbId : null, branch = ok ? t!.SbBranch : head,
                }, tx);
            return newId;
        });
        await PostInwardAsync(conn, id, await SystemUserAsync(conn));
        return await InwardAsync(conn, id);
    }

    private static async Task<bool> PostInwardAsync(NpgsqlConnection conn, long id, long userId) =>
        await conn.InTransactionAsync(async tx =>
        {
            await conn.ExecuteAsync("SELECT 1 FROM bank_inward WHERE id = @id FOR UPDATE", new { id }, tx);
            var i = await InwardAsync(conn, id, tx);
            if (i.Status != "PENDING") return false;
            var branch = await conn.ExecuteScalarAsync<short>("SELECT branch_id FROM bank_inward WHERE id = @id", new { id }, tx);
            var day = await conn.QuerySingleOrDefaultAsync<DateOnly?>("SELECT business_date FROM business_day WHERE branch_id = @b AND state = 'OPEN'", new { b = branch }, tx);
            if (day is null) return false;
            var s = await RowAsync(conn, tx);
            var who = i.PayerName is null ? "" : $" from {i.PayerName}";
            PostingLine credit;
            string status, narration;
            if (i.SbAccountNo is not null)
            {
                var gl = await conn.ExecuteScalarAsync<string>("SELECT control_gl_code FROM sub_account WHERE account_no = @a", new { a = i.SbAccountNo }, tx);
                credit = PostingLine.Cr(gl!, i.Amount, i.SbAccountNo);
                status = "CREDITED";
                narration = $"{i.Mode} received{who} to {i.Van} (UTR {i.Utr}), credited to {i.SbAccountNo}";
            }
            else
            {
                credit = PostingLine.Cr(UnidentifiedGl, i.Amount);
                status = "UNMATCHED";
                narration = $"{i.Mode} received{who} to unknown number {i.Van} (UTR {i.Utr}), held until placed";
            }
            var v = await LedgerService.PostAsync(conn, tx, branch, day.Value, VoucherTypes.Receipt, "BANK_CREDIT", narration, $"bankin:{id}", userId,
                [PostingLine.Dr(s.BankGl, i.Amount), credit]);
            await conn.ExecuteAsync("UPDATE bank_inward SET status = @status, voucher_id = @v WHERE id = @id", new { id, status, v = v.Id }, tx);
            await Audit.WriteAsync(conn, tx, userId, branch, status == "CREDITED" ? "BANK_CREDIT" : "BANK_CREDIT_UNMATCHED", "voucher", v.VoucherNo,
                new { i.Utr, i.Van, i.Amount, i.SbAccountNo });
            return true;
        });

    /// <summary>Money for an unknown number, once the manager knows whose it is: moved from unidentified receipts to that member's savings.</summary>
    public static async Task<InwardView> PlaceAsync(NpgsqlConnection conn, RequestContext ctx, long id, InwardPlace req)
    {
        ctx.Require("txn.approve");
        return await conn.InTransactionAsync(async tx =>
        {
            await conn.ExecuteAsync("SELECT 1 FROM bank_inward WHERE id = @id FOR UPDATE", new { id }, tx);
            var i = await InwardAsync(conn, id, tx);
            if (i.Status != "UNMATCHED") throw DomainException.Conflict("NOT_UNMATCHED", "Only money waiting to be placed can be placed");
            var sb = await SavingsAsync(conn, tx, req.MemberId) ?? throw new DomainException("NO_SAVINGS", "This member has no savings account");
            if (sb.Status != "ACTIVE") throw new DomainException("ACCOUNT_" + sb.Status, $"The savings account {sb.AccountNo} is not active");
            var day = await LedgerService.OpenDayAsync(conn, tx, ctx.BranchId);
            var v = await LedgerService.PostAsync(conn, tx, ctx.BranchId, day, VoucherTypes.Transfer, "BANK_CREDIT_PLACED",
                $"{i.Mode} of {i.ReceivedAt:dd-MM-yyyy} (UTR {i.Utr}) placed to {sb.AccountNo}", req.IdempotencyKey, ctx.UserId,
                [PostingLine.Dr(UnidentifiedGl, i.Amount), PostingLine.Cr(sb.ControlGl, i.Amount, sb.AccountNo)]);
            await conn.ExecuteAsync(
                "UPDATE bank_inward SET status = 'PLACED', member_id = @m, sb_sub_account_id = @sb, placed_voucher_id = @v, placed_by = @u WHERE id = @id",
                new { id, m = req.MemberId, sb = sb.Id, v = v.Id, u = ctx.UserId }, tx);
            await Audit.WriteAsync(conn, tx, ctx, "BANK_CREDIT_PLACED", "voucher", v.VoucherNo, new { i.Utr, i.Amount, sb.AccountNo });
            return await InwardAsync(conn, id, tx);
        });
    }

    /// <summary>Money nobody can place goes back to the payer through the bank: Dr unidentified receipts, Cr bank.</summary>
    public static async Task<InwardView> ReturnInwardAsync(NpgsqlConnection conn, RequestContext ctx, long id, InwardReturn req)
    {
        ctx.Require("txn.approve");
        if (string.IsNullOrWhiteSpace(req.Reason)) throw new DomainException("VALIDATION", "Write why the money is sent back");
        return await conn.InTransactionAsync(async tx =>
        {
            await conn.ExecuteAsync("SELECT 1 FROM bank_inward WHERE id = @id FOR UPDATE", new { id }, tx);
            var i = await InwardAsync(conn, id, tx);
            if (i.Status != "UNMATCHED") throw DomainException.Conflict("NOT_UNMATCHED", "Only money waiting to be placed can be sent back");
            var s = await RowAsync(conn, tx);
            var day = await LedgerService.OpenDayAsync(conn, tx, ctx.BranchId);
            var v = await LedgerService.PostAsync(conn, tx, ctx.BranchId, day, VoucherTypes.Payment, "BANK_CREDIT_RETURNED",
                $"{i.Mode} of {i.ReceivedAt:dd-MM-yyyy} (UTR {i.Utr}) sent back to the payer: {req.Reason.Trim()}", req.IdempotencyKey, ctx.UserId,
                [PostingLine.Dr(UnidentifiedGl, i.Amount), PostingLine.Cr(s.BankGl, i.Amount)]);
            await conn.ExecuteAsync("UPDATE bank_inward SET status = 'RETURNED', placed_voucher_id = @v, placed_by = @u, note = @note WHERE id = @id",
                new { id, v = v.Id, u = ctx.UserId, note = req.Reason.Trim() }, tx);
            await Audit.WriteAsync(conn, tx, ctx, "BANK_CREDIT_RETURNED", "voucher", v.VoucherNo, new { i.Utr, i.Amount, reason = req.Reason });
            return await InwardAsync(conn, id, tx);
        });
    }

    /// <summary>Simulation only: a member pays from their phone. Goes through the same check and credit as the bank's real calls.</summary>
    public static async Task<SimulatedCreditResult> SimulateCreditAsync(NpgsqlConnection conn, RequestContext ctx, SimulatedCredit req)
    {
        ctx.Require("txn.post");
        var s = await RowAsync(conn);
        if (s.Mode != "SIMULATE") throw new DomainException("NOT_SIMULATION", "Payments can be made up only while the bank connection is in simulation");
        if (req.Amount <= 0 || decimal.Round(req.Amount, 2) != req.Amount) throw new DomainException("INVALID_AMOUNT", "Enter an amount above zero with at most two decimals");
        var mode = (req.Mode ?? "UPI").ToUpperInvariant();
        if (mode is not ("UPI" or "IMPS" or "NEFT" or "RTGS")) throw new DomainException("VALIDATION", "Choose UPI, IMPS, NEFT or RTGS");
        var check = await ValidateAsync(conn, req.Van, req.Amount);
        if (!check.Valid) return new SimulatedCreditResult(false, check.Reason, null);
        var prefix = s.Provider == "AXIS" ? "UTIB" : "ICIC";
        var utr = prefix + string.Concat(Enumerable.Range(0, 12).Select(_ => System.Security.Cryptography.RandomNumberGenerator.GetInt32(10).ToString(CultureInfo.InvariantCulture)));
        var credit = await CreditAsync(conn, new InwardNotice(utr, req.Van, req.Amount, mode, string.IsNullOrWhiteSpace(req.PayerName) ? check.Name : req.PayerName.Trim(), "50100" + utr[^7..], "HDFC0001234"));
        return new SimulatedCreditResult(true, null, credit);
    }

    /// <summary>Simulation only: money to a number that is not ours (a payer's typing mistake), so the "place it" steps can be practised.</summary>
    public static async Task<InwardView> SimulateUnknownCreditAsync(NpgsqlConnection conn, RequestContext ctx, decimal amount)
    {
        ctx.Require("txn.post");
        var s = await RowAsync(conn);
        if (s.Mode != "SIMULATE") throw new DomainException("NOT_SIMULATION", "Payments can be made up only while the bank connection is in simulation");
        var utr = (s.Provider == "AXIS" ? "UTIB" : "ICIC") + DateTimeOffset.UtcNow.ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture);
        return await CreditAsync(conn, new InwardNotice(utr, s.VanPrefix + "9" + DateTimeOffset.UtcNow.ToString("HHmmssf", CultureInfo.InvariantCulture), amount, "NEFT", "UNKNOWN PAYER", null, null));
    }

    // ================================================================ statement

    private const string LineSelect = """
        SELECT l.id AS "Id", l.value_date AS "ValueDate", l.narration AS "Narration", l.ref AS "Ref", l.debit AS "Debit", l.credit AS "Credit",
               l.matched_kind AS "MatchedKind", l.matched_id AS "MatchedId", v.voucher_no AS "VoucherNo", u.full_name AS "MatchedBy", l.fetched_at AS "FetchedAt"
          FROM bank_statement_line l LEFT JOIN voucher v ON v.id = l.voucher_id LEFT JOIN app_user u ON u.id = l.matched_by
        """;

    public static async Task<StatementView> StatementAsync(NpgsqlConnection conn, RequestContext ctx, string? show)
    {
        ctx.Require("member.view");
        var open = show == "open";
        var items = (await conn.QueryAsync<StatementLineView>(LineSelect + $" {(open ? "WHERE l.matched_kind IS NULL" : "")} ORDER BY l.value_date DESC, l.id DESC LIMIT 400")).ToList();
        var s = await RowAsync(conn);
        var book = await conn.ExecuteScalarAsync<decimal>(
            "SELECT coalesce(sum(debit - credit), 0) FROM voucher_line vl JOIN voucher v ON v.id = vl.voucher_id WHERE vl.gl_code = @gl", new { gl = s.BankGl });
        var k = await conn.QuerySingleAsync<(int N, decimal Dr, decimal Cr, DateTime? Last)>(
            "SELECT count(*) FILTER (WHERE matched_kind IS NULL)::int, coalesce(sum(debit) FILTER (WHERE matched_kind IS NULL), 0), coalesce(sum(credit) FILTER (WHERE matched_kind IS NULL), 0), max(fetched_at) FROM bank_statement_line");
        // In the books but not yet on the bank's statement
        var pending = await conn.QuerySingleAsync<(int N, decimal Amount)>(
            """
            SELECT count(*)::int, coalesce(sum(a), 0) FROM (
              SELECT -p.amount AS a FROM bank_payment p WHERE p.voucher_id IS NOT NULL AND NOT EXISTS (SELECT 1 FROM bank_statement_line l WHERE l.matched_kind = 'PAYMENT' AND l.matched_id = p.id)
              UNION ALL
              SELECT i.amount FROM bank_inward i WHERE i.voucher_id IS NOT NULL AND NOT EXISTS (SELECT 1 FROM bank_statement_line l WHERE l.matched_kind = 'INWARD' AND l.matched_id = i.id)
            ) x
            """);
        return new StatementView(items, book, k.N, k.Dr, k.Cr, pending.N, pending.Amount, k.Last);
    }

    /// <summary>
    /// Takes the latest statement lines from the bank and matches them: payments and credits by their reference, cheques by number
    /// and amount (a deposited cheque the bank has credited is cleared, as the manager would). What is left waits for a decision.
    /// In simulation the bank's statement is made from what was sent and received, plus the bank's own charges.
    /// </summary>
    public static async Task<StatementFetchResult> FetchStatementAsync(NpgsqlConnection conn, RequestContext ctx)
    {
        ctx.Require("txn.approve");
        var s = await RowAsync(conn);
        if (s.Mode == "OFF") throw new DomainException("BANK_OFF", "The bank connection is off; switch it on in Settings");
        if (s.Mode == "LIVE") throw new DomainException("BANK_NOT_READY", "The live statement is fetched once the bank shares its specifications");
        var fetched = await SimulateStatementAsync(conn, s);
        int matched = 0, cheques = 0;
        var open = (await conn.QueryAsync<(long Id, string? Ref, decimal Debit, decimal Credit, string Narration)>(
            "SELECT id, ref, debit, credit, narration FROM bank_statement_line WHERE matched_kind IS NULL ORDER BY id")).ToList();
        foreach (var l in open)
        {
            if (l.Ref is null) continue;
            if (l.Debit > 0)
            {
                var pay = await conn.ExecuteScalarAsync<long?>("SELECT id FROM bank_payment WHERE bank_ref = @r AND amount = @a AND voucher_id IS NOT NULL", new { r = l.Ref, a = l.Debit });
                if (pay is { } p) { await MarkAsync(conn, l.Id, "PAYMENT", p, ctx.UserId); matched++; }
                continue;
            }
            var inward = await conn.ExecuteScalarAsync<long?>("SELECT id FROM bank_inward WHERE utr = @r AND amount = @a", new { r = l.Ref, a = l.Credit });
            if (inward is { } i) { await MarkAsync(conn, l.Id, "INWARD", i, ctx.UserId); matched++; continue; }
            var back = await conn.ExecuteScalarAsync<long?>("SELECT id FROM bank_payment WHERE bank_ref = @r AND amount = @a AND reversal_voucher_id IS NOT NULL", new { r = l.Ref, a = l.Credit });
            if (back is { } b) { await MarkAsync(conn, l.Id, "PAYMENT", b, ctx.UserId); matched++; continue; }
            var cheque = await conn.QuerySingleOrDefaultAsync<(long Id, string Status)?>(
                "SELECT id, status FROM cheque_inward WHERE cheque_no = @r AND amount = @a AND deposited_gl = @gl AND status IN ('DEPOSITED', 'CLEARED') ORDER BY id DESC LIMIT 1",
                new { r = l.Ref, a = l.Credit, gl = s.BankGl });
            if (cheque is { } c)
            {
                if (c.Status == "DEPOSITED")
                {
                    await Accounts.ChequeService.ClearAsync(conn, ctx, c.Id, new Accounts.ChequeClearInput($"stmt-chq:{l.Id}"));
                    cheques++;
                }
                await MarkAsync(conn, l.Id, "CHEQUE", c.Id, ctx.UserId);
                matched++;
            }
        }
        var left = await conn.ExecuteScalarAsync<int>("SELECT count(*)::int FROM bank_statement_line WHERE matched_kind IS NULL");
        await Audit.WriteAsync(conn, null, ctx, "BANK_STATEMENT_FETCHED", "bank_statement", null, new { fetched, matched, cheques, left });
        return new StatementFetchResult(fetched, matched, cheques, left);
    }

    private static Task MarkAsync(NpgsqlConnection conn, long lineId, string kind, long id, long userId) =>
        conn.ExecuteAsync("UPDATE bank_statement_line SET matched_kind = @kind, matched_id = @id, matched_by = @u, matched_at = now() WHERE id = @lineId AND matched_kind IS NULL",
            new { lineId, kind, id, u = userId });

    /// <summary>The bank's side, made from what the sangha sent and received, a credit for each cheque paid in, and a charge per payment.</summary>
    private static async Task<int> SimulateStatementAsync(NpgsqlConnection conn, SettingsRow s)
    {
        // The bank's value date follows the sangha's business day, so lines and vouchers agree in tests and in practice
        var day = await conn.ExecuteScalarAsync<DateOnly?>("SELECT max(business_date) FROM business_day") ?? DateOnly.FromDateTime(DateTime.Today);
        return await conn.ExecuteAsync(
            """
            INSERT INTO bank_statement_line (value_date, narration, ref, debit, credit, bank_line_id)
            SELECT coalesce(p.sent_on, @day), p.mode || ' ' || b.account_no || ' ' || coalesce(b.name_at_bank, b.holder_name), p.bank_ref, p.amount, 0, 'PAY-' || p.id
              FROM bank_payment p JOIN member_bank_account b ON b.id = p.bank_account_id
             WHERE p.voucher_id IS NOT NULL AND p.bank_ref IS NOT NULL
            UNION ALL
            SELECT @day, 'RETURN ' || coalesce(p.failure_reason, ''), p.bank_ref, 0, p.amount, 'REV-' || p.id
              FROM bank_payment p WHERE p.reversal_voucher_id IS NOT NULL AND p.bank_ref IS NOT NULL
            UNION ALL
            SELECT i.received_at::date, i.mode || ' FROM ' || coalesce(i.payer_name, '') || ' ' || i.van, i.utr, 0, i.amount, 'IN-' || i.id
              FROM bank_inward i
            UNION ALL
            SELECT @day, 'CLG CHQ ' || c.cheque_no || ' ' || c.drawee_bank, c.cheque_no, 0, c.amount, 'CHQ-' || c.id
              FROM cheque_inward c WHERE c.status = 'DEPOSITED' AND c.deposited_gl = @gl AND right(c.cheque_no, 2) <> '13'
            UNION ALL
            SELECT @day, @charge || ' (' || count(*) || ' payments)', NULL, round(count(*) * 5.90, 2), 0, 'CHG-' || to_char(@day, 'YYYYMMDD') || '-' || count(*)
              FROM bank_payment p WHERE p.sent_on = @day AND p.voucher_id IS NOT NULL HAVING count(*) > 0
            ON CONFLICT (bank_line_id) DO NOTHING
            """, new { day, gl = s.BankGl, charge = s.Provider == "AXIS" ? "Axis API payment charges" : "ICICI API payment charges" });
    }

    /// <summary>A line only the bank knows about (its charges, interest it paid) is posted from here: Dr expense / Cr bank, or Dr bank / Cr income.</summary>
    public static async Task<StatementLineView> PostLineAsync(NpgsqlConnection conn, RequestContext ctx, long id, StatementPost req)
    {
        ctx.Require("txn.approve");
        return await conn.InTransactionAsync(async tx =>
        {
            var l = await conn.QuerySingleOrDefaultAsync<StatementLineView>(LineSelect + " WHERE l.id = @id FOR UPDATE OF l", new { id }, tx) ?? throw DomainException.NotFound("Statement line");
            if (l.MatchedKind is not null) throw DomainException.Conflict("LINE_DONE", "This line is already matched or posted");
            var ok = await conn.ExecuteScalarAsync<bool>(
                "SELECT EXISTS (SELECT 1 FROM gl_account WHERE code = @c AND is_active AND allow_manual AND account_type = @t)",
                new { c = req.Gl, t = l.Debit > 0 ? "EXPENSE" : "INCOME" }, tx);
            if (!ok) throw new DomainException("VALIDATION", l.Debit > 0 ? "Choose an expense account, such as bank charges" : "Choose an income account, such as interest received");
            var s = await RowAsync(conn, tx);
            var day = await LedgerService.OpenDayAsync(conn, tx, ctx.BranchId);
            var amount = l.Debit > 0 ? l.Debit : l.Credit;
            var lines = l.Debit > 0
                ? new[] { PostingLine.Dr(req.Gl, amount), PostingLine.Cr(s.BankGl, amount) }
                : new[] { PostingLine.Dr(s.BankGl, amount), PostingLine.Cr(req.Gl, amount) };
            var v = await LedgerService.PostAsync(conn, tx, ctx.BranchId, day, l.Debit > 0 ? VoucherTypes.Payment : VoucherTypes.Receipt, "BANK_STATEMENT",
                $"From the bank statement of {l.ValueDate:dd-MM-yyyy}: {l.Narration}", req.IdempotencyKey, ctx.UserId, lines);
            await conn.ExecuteAsync("UPDATE bank_statement_line SET matched_kind = 'POSTED', voucher_id = @v, matched_by = @u, matched_at = now() WHERE id = @id",
                new { id, v = v.Id, u = ctx.UserId }, tx);
            await Audit.WriteAsync(conn, tx, ctx, "BANK_STATEMENT_POSTED", "voucher", v.VoucherNo, new { l.Narration, amount, req.Gl });
            return await conn.QuerySingleAsync<StatementLineView>(LineSelect + " WHERE l.id = @id", new { id }, tx);
        });
    }

    public static async Task<StatementLineView> IgnoreLineAsync(NpgsqlConnection conn, RequestContext ctx, long id, StatementIgnore req)
    {
        ctx.Require("txn.approve");
        if (string.IsNullOrWhiteSpace(req.Reason)) throw new DomainException("VALIDATION", "Write why this line needs no entry");
        var n = await conn.ExecuteAsync(
            "UPDATE bank_statement_line SET matched_kind = 'IGNORED', narration = left(narration || ' · ' || @r, 200), matched_by = @u, matched_at = now() WHERE id = @id AND matched_kind IS NULL",
            new { id, r = req.Reason.Trim(), u = ctx.UserId });
        if (n == 0) throw DomainException.Conflict("LINE_DONE", "This line is already matched or posted");
        await Audit.WriteAsync(conn, null, ctx, "BANK_STATEMENT_IGNORED", "bank_statement", id.ToString(CultureInfo.InvariantCulture), new { reason = req.Reason });
        return await conn.QuerySingleAsync<StatementLineView>(LineSelect + " WHERE l.id = @id", new { id });
    }

    // ================================================================ summary

    public static async Task<BankSummary> SummaryAsync(NpgsqlConnection conn, RequestContext ctx)
    {
        ctx.Require("member.view");
        var s = await RowAsync(conn);
        var k = await conn.QuerySingleAsync<(int ToApprove, int AtBank, int Unmatched, int Statement)>(
            """
            SELECT (SELECT count(*) FROM bank_payment WHERE status = 'PREPARED' AND branch_id = @b)::int,
                   (SELECT count(*) FROM bank_payment WHERE status = 'SENT' AND branch_id = @b)::int,
                   (SELECT count(*) FROM bank_inward WHERE status IN ('UNMATCHED', 'PENDING'))::int,
                   (SELECT count(*) FROM bank_statement_line WHERE matched_kind IS NULL)::int
            """, new { b = ctx.BranchId });
        return new BankSummary(s.Mode, s.Provider, k.ToApprove, k.AtBank, k.Unmatched, k.Statement, s.PerPaymentLimit);
    }

    /// <summary>The bank's calls to us carry the secret from the settings; anything else is refused.</summary>
    public static async Task<bool> HookAllowedAsync(NpgsqlConnection conn, string? secret)
    {
        var s = await RowAsync(conn);
        return s.Mode != "OFF" && !string.IsNullOrEmpty(secret)
               && System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(System.Text.Encoding.UTF8.GetBytes(secret), System.Text.Encoding.UTF8.GetBytes(s.HookSecret));
    }
}

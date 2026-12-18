using System.Text.Json;
using Dapper;
using Npgsql;
using Sangha.Core.Common;
using Sangha.Core.Data;
using Sangha.Core.Ledger;

namespace Sangha.Core.Accounts;

public sealed record AccountDto(
    string AccountNo, string ProductCode, string ProductKind, string ProductNameEn, string ProductNameKn,
    long? MemberId, string OwnerName, string Status, decimal Balance, decimal AvailableBalance, string BranchCode,
    string? Link = null);

public sealed record StatementLine(long VoucherId, string VoucherNo, DateOnly BusinessDate, string EventCode,
    string? Narration, decimal Debit, decimal Credit, decimal Balance);

public sealed record CashTxn(decimal Amount, string? Narration, string IdempotencyKey);

public sealed record TxnResult(string Status, long? VoucherId, string? VoucherNo, long? ApprovalId, decimal NewBalance);

public sealed record ApprovalLine(string GlCode, string NameEn, string NameKn, string? AccountNo, decimal Debit, decimal Credit);

public sealed record ApprovalDto(long Id, string Kind, decimal Amount, string? AccountNo, string? OwnerName,
    string MakerName, string? Reason, DateTime CreatedAt, string? VoucherKind = null, string? Party = null,
    IReadOnlyList<ApprovalLine>? Lines = null, long? GoldLoanId = null, long? TermLoanId = null);

public sealed record DrawerDto(string AccountNo, decimal Balance);

/// <summary>Savings product rules, read from product.rules JSON.</summary>
public sealed record SavingsRules(decimal MinBalance, decimal MinOpening, decimal ApprovalAbove)
{
    public static SavingsRules Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var r = doc.RootElement;
        decimal Get(string name, decimal fallback) => r.TryGetProperty(name, out var v) ? v.GetDecimal() : fallback;
        return new SavingsRules(Get("min_balance", 0), Get("min_opening", 0), Get("approval_above", decimal.MaxValue));
    }
}

public static class AccountService
{
    private const string AccountSelect =
        """
        SELECT s.account_no AS "AccountNo", p.code AS "ProductCode", p.kind AS "ProductKind",
               p.name_en AS "ProductNameEn", p.name_kn AS "ProductNameKn", s.member_id AS "MemberId",
               s.owner_name AS "OwnerName", s.status AS "Status", ab.balance AS "Balance",
               b.code AS "BranchCode", p.rules::text AS "Rules", s.branch_id AS "BranchId",
               s.control_gl_code AS "ControlGl"
          FROM sub_account s
          JOIN product p          ON p.id = s.product_id
          JOIN account_balance ab ON ab.sub_account_id = s.id
          JOIN branch b           ON b.id = s.branch_id
        """;

    private sealed record AccountRow(string AccountNo, string ProductCode, string ProductKind, string ProductNameEn,
        string ProductNameKn, long? MemberId, string OwnerName, string Status, decimal Balance, string BranchCode,
        string Rules, short BranchId, string ControlGl)
    {
        public AccountDto ToDto()
        {
            var available = ProductKind == "SAVINGS"
                ? Math.Max(0, Balance - SavingsRules.Parse(Rules).MinBalance)
                : 0m;
            return new AccountDto(AccountNo, ProductCode, ProductKind, ProductNameEn, ProductNameKn, MemberId,
                OwnerName, Status, Balance, Status == "ACTIVE" ? available : 0m, BranchCode);
        }
    }

    private static async Task<AccountRow> LoadAsync(NpgsqlConnection conn, NpgsqlTransaction? tx, string accountNo, bool forUpdate = false)
    {
        var sql = AccountSelect + " WHERE s.account_no = @accountNo" + (forUpdate ? " FOR UPDATE OF ab" : "");
        return await conn.QuerySingleOrDefaultAsync<AccountRow>(sql, new { accountNo = accountNo.Trim().ToUpperInvariant() }, tx)
               ?? throw DomainException.NotFound("Account");
    }

    public static async Task<AccountDto> GetAsync(NpgsqlConnection conn, RequestContext ctx, string accountNo)
    {
        ctx.Require("account.view");
        return (await LoadAsync(conn, null, accountNo)).ToDto();
    }

    /// <summary>A member's accounts, each with the screen that shows it (loans by their loan id, deposits by account number).</summary>
    public static async Task<IReadOnlyList<AccountDto>> ForMemberAsync(NpgsqlConnection conn, long memberId)
    {
        var links = (await conn.QueryAsync<(string AccountNo, string? Link)>(
            """
            SELECT s.account_no,
                   CASE WHEN ln.id IS NOT NULL THEN '/loans/' || ln.id
                        WHEN gl.id IS NOT NULL THEN '/gold/' || gl.id
                        WHEN dl.id IS NOT NULL THEN '/dl/' || dl.id
                        WHEN p.kind = 'FIXED' THEN '/fd/' || s.account_no
                        WHEN p.kind = 'RECURRING' THEN '/rd/' || s.account_no
                        WHEN p.kind = 'PIGMY' THEN '/pigmy/' || s.account_no END
              FROM sub_account s
              JOIN product p ON p.id = s.product_id
              LEFT JOIN ln_loan ln ON ln.sub_account_id = s.id
              LEFT JOIN gold_loan gl ON gl.sub_account_id = s.id
              LEFT JOIN dl_loan dl ON dl.sub_account_id = s.id
             WHERE s.member_id = @memberId
            """, new { memberId })).ToDictionary(r => r.AccountNo, r => r.Link);
        return (await conn.QueryAsync<AccountRow>(AccountSelect + " WHERE s.member_id = @memberId ORDER BY p.id, s.id", new { memberId }))
            .Select(r => r.ToDto() with { Link = links.GetValueOrDefault(r.AccountNo) }).ToList();
    }

    public static async Task<IReadOnlyList<StatementLine>> StatementAsync(NpgsqlConnection conn, RequestContext ctx,
        string accountNo, DateOnly? from, DateOnly? to)
    {
        ctx.Require("account.view");
        await LoadAsync(conn, null, accountNo);
        return (await conn.QueryAsync<StatementLine>(
            """
            SELECT voucher_id AS "VoucherId", voucher_no AS "VoucherNo", business_date AS "BusinessDate",
                   event_code AS "EventCode", narration AS "Narration", debit AS "Debit", credit AS "Credit",
                   running_balance AS "Balance"
              FROM v_account_statement
             WHERE account_no = @accountNo
               AND (@from::date IS NULL OR business_date >= @from::date)
               AND (@to::date IS NULL OR business_date <= @to::date)
             ORDER BY voucher_id, line_no
            """, new { accountNo = accountNo.Trim().ToUpperInvariant(), from, to })).ToList();
    }

    public static async Task<DrawerDto> DrawerAsync(NpgsqlConnection conn, RequestContext ctx)
    {
        var acct = await LedgerService.DrawerAsync(conn, null, ctx.UserId, ctx.BranchId);
        var balance = await conn.ExecuteScalarAsync<decimal>(
            "SELECT ab.balance FROM account_balance ab JOIN sub_account s ON s.id = ab.sub_account_id WHERE s.account_no = @acct", new { acct });
        return new DrawerDto(acct, balance);
    }

    public static async Task<TxnResult> DepositAsync(NpgsqlConnection conn, RequestContext ctx, string accountNo, CashTxn txn)
    {
        ctx.Require("txn.post");
        ValidateAmount(txn.Amount);
        return await conn.InTransactionAsync(async tx =>
        {
            var account = await LoadAsync(conn, tx, accountNo, forUpdate: true);
            EnsureSavingsHere(ctx, account);
            var day = await LedgerService.OpenDayAsync(conn, tx, ctx.BranchId);
            var drawer = await LedgerService.DrawerAsync(conn, tx, ctx.UserId, ctx.BranchId);
            var voucher = await LedgerService.PostAsync(conn, tx, ctx.BranchId, day, VoucherTypes.Receipt, "SB_DEPOSIT_CASH",
                txn.Narration ?? "Cash deposit", txn.IdempotencyKey, ctx.UserId,
                [PostingLine.Dr("3102", txn.Amount, drawer), PostingLine.Cr(account.ProductCodeGl(), txn.Amount, account.AccountNo)]);
            // A retry with the same key returns the first voucher; log the deposit once, not per retry
            if (!voucher.Replayed)
                await Audit.WriteAsync(conn, tx, ctx, "SB_DEPOSIT_CASH", "voucher", voucher.VoucherNo, new { account.AccountNo, txn.Amount });
            var balance = (await LoadAsync(conn, tx, account.AccountNo)).Balance;
            return new TxnResult("POSTED", voucher.Id, voucher.VoucherNo, null, balance);
        });
    }

    public static async Task<TxnResult> WithdrawAsync(NpgsqlConnection conn, RequestContext ctx, string accountNo, CashTxn txn)
    {
        ctx.Require("txn.post");
        ValidateAmount(txn.Amount);
        return await conn.InTransactionAsync(async tx =>
        {
            var account = await LoadAsync(conn, tx, accountNo, forUpdate: true);
            EnsureSavingsHere(ctx, account);
            var rules = SavingsRules.Parse(account.Rules);
            EnsureMinBalance(account, rules, txn.Amount);
            await LedgerService.OpenDayAsync(conn, tx, ctx.BranchId);
            var drawer = await LedgerService.DrawerAsync(conn, tx, ctx.UserId, ctx.BranchId);

            if (txn.Amount > rules.ApprovalAbove)
            {
                // Same idempotency key twice returns the same pending request
                var existing = await conn.QuerySingleOrDefaultAsync<long?>(
                    "SELECT id FROM txn_request WHERE payload->>'idempotencyKey' = @key", new { key = txn.IdempotencyKey }, tx);
                var requestId = existing ?? await conn.ExecuteScalarAsync<long>(
                    """
                    INSERT INTO txn_request (branch_id, kind, payload, amount, reason, maker_id)
                    VALUES (@branchId, 'SB_WITHDRAWAL_CASH', @payload::jsonb, @amount, @reason, @makerId)
                    RETURNING id
                    """,
                    new
                    {
                        branchId = ctx.BranchId,
                        payload = JsonSerializer.Serialize(new { accountNo = account.AccountNo, drawer, narration = txn.Narration, idempotencyKey = txn.IdempotencyKey }),
                        amount = txn.Amount,
                        reason = $"Above approval limit of {rules.ApprovalAbove:0.00}",
                        makerId = ctx.UserId
                    }, tx);
                await Audit.WriteAsync(conn, tx, ctx, "APPROVAL_REQUESTED", "txn_request", requestId.ToString(), new { account.AccountNo, txn.Amount });
                return new TxnResult("PENDING_APPROVAL", null, null, requestId, account.Balance);
            }

            var day = await LedgerService.OpenDayAsync(conn, tx, ctx.BranchId);
            var voucher = await LedgerService.PostAsync(conn, tx, ctx.BranchId, day, VoucherTypes.Payment, "SB_WITHDRAWAL_CASH",
                txn.Narration ?? "Cash withdrawal", txn.IdempotencyKey, ctx.UserId,
                [PostingLine.Dr(account.ProductCodeGl(), txn.Amount, account.AccountNo), PostingLine.Cr("3102", txn.Amount, drawer)]);
            if (!voucher.Replayed)
                await Audit.WriteAsync(conn, tx, ctx, "SB_WITHDRAWAL_CASH", "voucher", voucher.VoucherNo, new { account.AccountNo, txn.Amount });
            var balance = (await LoadAsync(conn, tx, account.AccountNo)).Balance;
            return new TxnResult("POSTED", voucher.Id, voucher.VoucherNo, null, balance);
        });
    }

    public static async Task<IReadOnlyList<ApprovalDto>> PendingApprovalsAsync(NpgsqlConnection conn, RequestContext ctx)
    {
        ctx.Require("txn.post");
        var rows = (await conn.QueryAsync<ApprovalRow>(
            """
            SELECT r.id AS "Id", r.kind AS "Kind", r.amount AS "Amount", r.payload->>'accountNo' AS "AccountNo",
                   coalesce(s.owner_name, (SELECT m.name_en FROM member m WHERE m.id = (r.payload->>'memberId')::bigint)) AS "OwnerName",
                   u.full_name AS "MakerName", r.reason AS "Reason", r.created_at AS "CreatedAt",
                   r.payload::text AS "Payload"
              FROM txn_request r
              JOIN app_user u          ON u.id = r.maker_id
              LEFT JOIN sub_account s  ON s.account_no = r.payload->>'accountNo'
             WHERE r.branch_id = @branchId AND r.status = 'PENDING'
             ORDER BY r.created_at
            """, new { branchId = ctx.BranchId })).ToList();
        var names = (await conn.QueryAsync<(string Code, string NameEn, string NameKn)>("SELECT code, name_en, name_kn FROM gl_account"))
            .ToDictionary(g => g.Code);
        return rows.Select(r =>
        {
            if (r.Kind == Loans.GoldLoanService.RequestKind)
            {
                using var gd = JsonDocument.Parse(r.Payload);
                return new ApprovalDto(r.Id, r.Kind, r.Amount, null, r.OwnerName, r.MakerName, r.Reason, r.CreatedAt,
                    GoldLoanId: gd.RootElement.GetProperty("loanId").GetInt64());
            }
            if (r.Kind == Loans.TermLoanService.RequestKind)
            {
                using var td = JsonDocument.Parse(r.Payload);
                return new ApprovalDto(r.Id, r.Kind, r.Amount, null, r.OwnerName, r.MakerName, r.Reason, r.CreatedAt,
                    TermLoanId: td.RootElement.GetProperty("loanId").GetInt64());
            }
            if (r.Kind != Ledger.ManualVouchers.RequestKind)
                return new ApprovalDto(r.Id, r.Kind, r.Amount, r.AccountNo, r.OwnerName, r.MakerName, r.Reason, r.CreatedAt);
            using var doc = JsonDocument.Parse(r.Payload);
            var input = doc.RootElement.GetProperty("input");
            var lines = doc.RootElement.GetProperty("lines").EnumerateArray().Select(l =>
            {
                var gl = l.GetProperty("gl").GetString()!;
                var (_, en, kn) = names.GetValueOrDefault(gl, (gl, gl, gl));
                decimal Amt(string p) => l.TryGetProperty(p, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDecimal() : 0;
                var acct = l.TryGetProperty("accountNo", out var a) && a.ValueKind == JsonValueKind.String ? a.GetString() : null;
                return new ApprovalLine(gl, en, kn, acct, Amt("debit"), Amt("credit"));
            }).ToList();
            var party = input.TryGetProperty("party", out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;
            return new ApprovalDto(r.Id, r.Kind, r.Amount, null, null, r.MakerName, r.Reason, r.CreatedAt,
                input.GetProperty("kind").GetString(), party, lines);
        }).ToList();
    }

    private sealed record ApprovalRow(long Id, string Kind, decimal Amount, string? AccountNo, string? OwnerName, string MakerName,
        string? Reason, DateTime CreatedAt, string Payload);

    public static async Task<TxnResult> ApproveAsync(NpgsqlConnection conn, RequestContext ctx, long requestId)
    {
        ctx.Require("txn.approve");
        return await conn.InTransactionAsync(async tx =>
        {
            var req = await conn.QuerySingleOrDefaultAsync<(string Kind, string Payload, decimal Amount, long MakerId, string Status, short BranchId)>(
                "SELECT kind, payload::text, amount, maker_id, status, branch_id FROM txn_request WHERE id = @requestId FOR UPDATE",
                new { requestId }, tx);
            if (req.Kind is null || req.BranchId != ctx.BranchId) throw DomainException.NotFound("Approval request");
            if (req.Status != "PENDING") throw DomainException.Conflict("NOT_PENDING", $"This request is already {req.Status}");
            if (req.MakerId == ctx.UserId) throw DomainException.Conflict("CHECKER_IS_MAKER", "You cannot approve your own request");

            if (req.Kind == Ledger.ManualVouchers.RequestKind)
            {
                var posted = await Ledger.ManualVouchers.ApproveAsync(conn, tx, ctx, requestId, req.Payload, req.MakerId);
                await conn.ExecuteAsync(
                    "UPDATE txn_request SET status = 'POSTED', checker_id = @checker, voucher_id = @voucherId, decided_at = now() WHERE id = @requestId",
                    new { checker = ctx.UserId, voucherId = posted.Id, requestId }, tx);
                await Audit.WriteAsync(conn, tx, ctx, "APPROVAL_APPROVED", "txn_request", requestId.ToString(), new { posted.VoucherNo });
                return new TxnResult("POSTED", posted.Id, posted.VoucherNo, requestId, 0m);
            }

            if (req.Kind == Loans.GoldLoanService.RequestKind)
            {
                var loan = await Loans.GoldLoanService.ApproveAsync(conn, tx, ctx, requestId, req.Payload, req.MakerId);
                await conn.ExecuteAsync(
                    "UPDATE txn_request SET status = 'POSTED', checker_id = @checker, voucher_id = @voucherId, decided_at = now() WHERE id = @requestId",
                    new { checker = ctx.UserId, voucherId = loan.Id, requestId }, tx);
                await Audit.WriteAsync(conn, tx, ctx, "APPROVAL_APPROVED", "txn_request", requestId.ToString(), new { loan.VoucherNo });
                return new TxnResult("POSTED", loan.Id, loan.VoucherNo, requestId, 0m);
            }

            if (req.Kind == Loans.TermLoanService.RequestKind)
            {
                var loan = await Loans.TermLoanService.ApproveAsync(conn, tx, ctx, req.Payload, req.MakerId);
                await conn.ExecuteAsync(
                    "UPDATE txn_request SET status = 'POSTED', checker_id = @checker, voucher_id = @voucherId, decided_at = now() WHERE id = @requestId",
                    new { checker = ctx.UserId, voucherId = loan.Id, requestId }, tx);
                await Audit.WriteAsync(conn, tx, ctx, "APPROVAL_APPROVED", "txn_request", requestId.ToString(), new { loan.VoucherNo });
                return new TxnResult("POSTED", loan.Id, loan.VoucherNo, requestId, 0m);
            }

            if (req.Kind == "MEMBER_CLOSURE")
            {
                var closure = await Members.MemberService.ApproveClosureAsync(conn, tx, ctx, requestId, req.Payload, req.MakerId);
                await conn.ExecuteAsync(
                    "UPDATE txn_request SET status = 'POSTED', checker_id = @checker, voucher_id = @voucherId, decided_at = now() WHERE id = @requestId",
                    new { checker = ctx.UserId, voucherId = closure.Id, requestId }, tx);
                await Audit.WriteAsync(conn, tx, ctx, "APPROVAL_APPROVED", "txn_request", requestId.ToString(), new { closure.VoucherNo });
                return new TxnResult("POSTED", closure.Id, closure.VoucherNo, requestId, 0m);
            }

            using var doc = JsonDocument.Parse(req.Payload);
            var p = doc.RootElement;
            var accountNo = p.GetProperty("accountNo").GetString()!;
            var drawer = p.GetProperty("drawer").GetString()!;
            var narration = p.TryGetProperty("narration", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString() : null;
            var key = p.GetProperty("idempotencyKey").GetString()!;

            var account = await LoadAsync(conn, tx, accountNo, forUpdate: true);
            EnsureMinBalance(account, SavingsRules.Parse(account.Rules), req.Amount);
            var day = await LedgerService.OpenDayAsync(conn, tx, ctx.BranchId);
            var voucher = await LedgerService.PostAsync(conn, tx, ctx.BranchId, day, VoucherTypes.Payment, req.Kind,
                narration ?? "Cash withdrawal (approved)", key, req.MakerId,
                [PostingLine.Dr(account.ProductCodeGl(), req.Amount, accountNo), PostingLine.Cr("3102", req.Amount, drawer)],
                checkerId: ctx.UserId);
            await conn.ExecuteAsync(
                "UPDATE txn_request SET status = 'POSTED', checker_id = @checker, voucher_id = @voucherId, decided_at = now() WHERE id = @requestId",
                new { checker = ctx.UserId, voucherId = voucher.Id, requestId }, tx);
            await Audit.WriteAsync(conn, tx, ctx, "APPROVAL_APPROVED", "txn_request", requestId.ToString(), new { voucher.VoucherNo });
            var balance = (await LoadAsync(conn, tx, accountNo)).Balance;
            return new TxnResult("POSTED", voucher.Id, voucher.VoucherNo, requestId, balance);
        });
    }

    public static async Task RejectAsync(NpgsqlConnection conn, RequestContext ctx, long requestId, string reason)
    {
        ctx.Require("txn.approve");
        if (string.IsNullOrWhiteSpace(reason) || reason.Trim().Length < 3)
            throw new DomainException("REASON_REQUIRED", "Give a reason for rejecting");
        await conn.InTransactionAsync(async tx =>
        {
            var rows = await conn.ExecuteAsync(
                """
                UPDATE txn_request SET status = 'REJECTED', checker_id = @checker, decided_at = now(),
                       reason = coalesce(reason || ' | ', '') || 'Rejected: ' || @reason
                 WHERE id = @requestId AND branch_id = @branchId AND status = 'PENDING' AND maker_id <> @checker
                """, new { checker = ctx.UserId, reason = reason.Trim(), requestId, branchId = ctx.BranchId }, tx);
            if (rows == 0) throw DomainException.Conflict("NOT_PENDING", "This request is not pending, or it is your own");
            await Loans.GoldLoanService.RejectAsync(conn, tx, requestId);
            await Loans.TermLoanService.RejectAsync(conn, tx, requestId);
            await Audit.WriteAsync(conn, tx, ctx, "APPROVAL_REJECTED", "txn_request", requestId.ToString(), new { reason });
            return 0;
        });
    }

    public static async Task<TxnResult> ReverseAsync(NpgsqlConnection conn, RequestContext ctx, long voucherId, string reason)
    {
        ctx.Require("txn.reverse");
        if (string.IsNullOrWhiteSpace(reason) || reason.Trim().Length < 3)
            throw new DomainException("REASON_REQUIRED", "Give a reason for the reversal");
        return await conn.InTransactionAsync(async tx =>
        {
            var branch = await conn.QuerySingleOrDefaultAsync<short?>("SELECT branch_id FROM voucher WHERE id = @voucherId", new { voucherId }, tx);
            if (branch != ctx.BranchId) throw DomainException.NotFound("Voucher");
            var existing = await conn.QuerySingleOrDefaultAsync<string>(
                "SELECT voucher_no FROM voucher WHERE reverses_voucher_id = @voucherId", new { voucherId }, tx);
            if (existing is not null)
                throw DomainException.Conflict("ALREADY_REVERSED", $"This voucher was already reversed by {existing}");
            var day = await LedgerService.OpenDayAsync(conn, tx, ctx.BranchId);
            var voucher = await LedgerService.ReverseAsync(conn, tx, voucherId, day, ctx.UserId, reason.Trim());
            await Audit.WriteAsync(conn, tx, ctx, "VOUCHER_REVERSED", "voucher", voucher.VoucherNo, new { originalId = voucherId, reason });
            return new TxnResult("POSTED", voucher.Id, voucher.VoucherNo, null, 0);
        });
    }

    private static string ProductCodeGl(this AccountRow account) => account.ProductKind switch
    {
        "SAVINGS" => account.ControlGl,
        _ => throw new DomainException("UNSUPPORTED_PRODUCT", $"{account.ProductKind} accounts are not handled at the counter yet")
    };

    private static void ValidateAmount(decimal amount)
    {
        if (amount <= 0 || decimal.Round(amount, 2) != amount)
            throw new DomainException("INVALID_AMOUNT", "Enter an amount above zero with at most two decimals");
        if (amount > 100_000_000)
            throw new DomainException("INVALID_AMOUNT", "Amount is too large");
    }

    private static void EnsureSavingsHere(RequestContext ctx, AccountRow account)
    {
        if (account.ProductKind != "SAVINGS")
            throw new DomainException("UNSUPPORTED_PRODUCT", "Only savings accounts take cash deposits and withdrawals here");
        if (account.BranchId != ctx.BranchId)
            throw new DomainException("OTHER_BRANCH_ACCOUNT", $"This account belongs to branch {account.BranchCode}");
        if (account.Status != "ACTIVE")
            throw new DomainException("ACCOUNT_" + account.Status, $"This account is {account.Status.ToLowerInvariant()}");
    }

    private static void EnsureMinBalance(AccountRow account, SavingsRules rules, decimal amount)
    {
        if (account.Balance - amount < rules.MinBalance)
            throw new DomainException("MIN_BALANCE",
                $"Withdrawal would leave {account.Balance - amount:0.00}; minimum balance is {rules.MinBalance:0.00}");
    }
}

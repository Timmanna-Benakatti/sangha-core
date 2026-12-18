using Dapper;
using Npgsql;
using Sangha.Core.Accounts;
using Sangha.Core.Common;
using Sangha.Core.Data;
using Sangha.Core.Ledger;

namespace Sangha.Core.Members;

public sealed record OpenSavings(decimal OpeningDeposit, string IdempotencyKey);
public sealed record SavingsOpened(string AccountNo, long VoucherId, string VoucherNo, decimal Amount);
public sealed record SavingsOpenInfo(decimal MinOpening, bool CanOpen, string? Reason);

public static partial class MemberService
{
    /// <summary>What the "Open savings account" form needs: the minimum opening deposit and whether it can be opened.</summary>
    public static async Task<SavingsOpenInfo> SavingsOpenInfoAsync(NpgsqlConnection conn, RequestContext ctx, long memberId)
    {
        ctx.Require("member.view");
        var savings = await conn.QuerySingleOrDefaultAsync<ProductRow>(
            "SELECT id AS Id, code AS Code, control_gl_code AS ControlGl, account_prefix AS AccountPrefix, rules::text AS Rules FROM product WHERE kind = 'SAVINGS' AND is_active ORDER BY id LIMIT 1");
        var reason = savings is null ? "PRODUCT_MISSING" : await BlockerAsync(conn, null, memberId);
        return new SavingsOpenInfo(savings is null ? 0 : SavingsRules.Parse(savings.Rules).MinOpening, reason is null, reason);
    }

    /// <summary>
    /// Opens a savings account for a member who was admitted without one, with an opening deposit taken in cash
    /// at the counter (one receipt voucher). Same minimum as at admission.
    /// </summary>
    public static async Task<SavingsOpened> OpenSavingsAsync(NpgsqlConnection conn, RequestContext ctx, long memberId, OpenSavings req)
    {
        ctx.Require("txn.post");
        ctx.Require("account.open");
        if (string.IsNullOrWhiteSpace(req.IdempotencyKey)) throw new DomainException("VALIDATION", "idempotencyKey is required");
        if (req.OpeningDeposit <= 0 || decimal.Round(req.OpeningDeposit, 2) != req.OpeningDeposit)
            throw new DomainException("VALIDATION", "Opening deposit must be a positive amount");

        return await conn.InTransactionAsync(async tx =>
        {
            // A retry returns what the first attempt did
            var done = await conn.QuerySingleOrDefaultAsync<SavingsOpened>(
                """
                SELECT details->>'accountNo' AS AccountNo, (details->>'voucherId')::bigint AS VoucherId,
                       details->>'voucherNo' AS VoucherNo, (details->>'amount')::numeric AS Amount
                  FROM audit_log WHERE action = 'SAVINGS_OPENED' AND details->>'idempotencyKey' = @key
                """, new { key = req.IdempotencyKey }, tx);
            if (done is not null) return done;

            var name = await conn.QuerySingleOrDefaultAsync<string>(
                "SELECT name_en FROM member WHERE id = @memberId FOR UPDATE", new { memberId }, tx)
                ?? throw DomainException.NotFound("Member");
            if (await BlockerAsync(conn, tx, memberId) is { } code)
                throw code switch
                {
                    "HAS_SAVINGS" => DomainException.Conflict("HAS_SAVINGS", "This member already has a savings account"),
                    "CLOSURE_PENDING" => DomainException.Conflict("CLOSURE_PENDING", "A membership closure is waiting for approval"),
                    _ => DomainException.Conflict("MEMBER_NOT_ACTIVE", "The member is not active"),
                };

            var day = await LedgerService.OpenDayAsync(conn, tx, ctx.BranchId);
            var drawer = await LedgerService.DrawerAsync(conn, tx, ctx.UserId, ctx.BranchId);
            var savings = await ProductAsync(conn, tx, "SAVINGS");
            var rules = SavingsRules.Parse(savings.Rules);
            if (req.OpeningDeposit < rules.MinOpening)
                throw new DomainException("MIN_OPENING", $"Savings opening deposit must be at least {rules.MinOpening:0.00}");

            var accountNo = await OpenAccountAsync(conn, tx, ctx, memberId, name, savings, day);
            var voucher = await LedgerService.PostAsync(conn, tx, ctx.BranchId, day, VoucherTypes.Receipt, "SB_OPEN",
                $"Savings account opened: {name}", req.IdempotencyKey, ctx.UserId,
                [PostingLine.Dr("3102", req.OpeningDeposit, drawer), PostingLine.Cr(savings.ControlGl, req.OpeningDeposit, accountNo)]);

            await Audit.WriteAsync(conn, tx, ctx, "SAVINGS_OPENED", "member", memberId.ToString(),
                new { idempotencyKey = req.IdempotencyKey, accountNo, voucherId = voucher.Id, voucherNo = voucher.VoucherNo, amount = req.OpeningDeposit });
            return new SavingsOpened(accountNo, voucher.Id, voucher.VoucherNo, req.OpeningDeposit);
        });
    }

    private static async Task<string?> BlockerAsync(NpgsqlConnection conn, NpgsqlTransaction? tx, long memberId)
    {
        var row = await conn.QuerySingleOrDefaultAsync<(string Status, bool HasSavings, bool ClosurePending)>(
            """
            SELECT m.status,
                   EXISTS (SELECT 1 FROM sub_account s JOIN product p ON p.id = s.product_id
                            WHERE s.member_id = m.id AND p.kind = 'SAVINGS' AND s.status <> 'CLOSED'),
                   EXISTS (SELECT 1 FROM txn_request r WHERE r.kind = 'MEMBER_CLOSURE' AND r.status = 'PENDING'
                            AND (r.payload->>'memberId')::bigint = m.id)
              FROM member m WHERE m.id = @memberId
            """, new { memberId }, tx);
        return row.Status is null ? "NOT_FOUND"
            : row.Status != "ACTIVE" ? "MEMBER_NOT_ACTIVE"
            : row.HasSavings ? "HAS_SAVINGS"
            : row.ClosurePending ? "CLOSURE_PENDING" : null;
    }
}

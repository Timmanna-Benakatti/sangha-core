using System.Text.Json;
using Dapper;
using Npgsql;
using Sangha.Core.Common;
using Sangha.Core.Data;

namespace Sangha.Core.Ledger;

/// <summary>An account head a manual voucher may use.</summary>
public sealed record HeadOption(string Code, string NameEn, string NameKn, string GroupCode, string GroupEn, string GroupKn, string AccountType);

/// <summary>Where money can be paid from or received into: a cash drawer, the main safe, or a bank account.</summary>
public sealed record FundOption(string Key, string Kind, string NameEn, string NameKn, string? AccountNo, decimal Balance);

public sealed record ManualVoucherOptions(
    IReadOnlyList<HeadOption> PaymentHeads, IReadOnlyList<HeadOption> ReceiptHeads, IReadOnlyList<HeadOption> JournalHeads,
    IReadOnlyList<FundOption> Funds, bool PostsDirectly, DateOnly? BusinessDate);

public sealed record VoucherLineInput(string GlCode, decimal? Amount = null, decimal? Debit = null, decimal? Credit = null, string? Note = null);

/// <summary>
/// One entry form for the four kinds. PAYMENT and RECEIPT: Lines carry heads and amounts, Fund pays or receives.
/// TRANSFER: Fund to ToFund, Amount. JOURNAL: Lines carry Debit or Credit; no cash.
/// </summary>
public sealed record ManualVoucherInput(
    string Kind, string? Fund, string? ToFund, decimal? Amount, IReadOnlyList<VoucherLineInput>? Lines,
    string? Party, string? ReferenceNo, string? PaymentMode, string? InstrumentNo, string? Narration, string IdempotencyKey);

public sealed record ManualVoucherResult(string Status, long? VoucherId, string? VoucherNo, long? RequestId, decimal Amount);

public static class ManualVouchers
{
    public const string RequestKind = "MANUAL_VOUCHER";
    private static readonly string[] Kinds = ["PAYMENT", "RECEIPT", "TRANSFER", "JOURNAL"];
    private static readonly string[] Modes = ["CASH", "CHEQUE", "NEFT", "UPI", "OTHER"];
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    // ------------------------------------------------------------------ options

    public static async Task<ManualVoucherOptions> OptionsAsync(NpgsqlConnection conn, RequestContext ctx)
    {
        ctx.Require("txn.post");
        var heads = (await conn.QueryAsync<HeadRow>(
            """
            SELECT g.code AS "Code", g.name_en AS "NameEn", g.name_kn AS "NameKn", p.code AS "GroupCode", p.name_en AS "GroupEn",
                   p.name_kn AS "GroupKn", g.account_type AS "AccountType"
              FROM gl_account g JOIN gl_account p ON p.code = g.parent_code
             WHERE g.level = 3 AND g.is_active AND g.allow_manual AND NOT g.is_control AND g.parent_code <> '3100'
             ORDER BY g.code
            """)).ToList();
        HeadOption H(HeadRow r) => new(r.Code, r.NameEn, r.NameKn, r.GroupCode, r.GroupEn, r.GroupKn, r.AccountType);
        bool NotBank(HeadRow r) => r.GroupCode != "3200";

        var payment = heads.Where(r => NotBank(r) && r.AccountType is "EXPENSE" or "ASSET" or "LIABILITY")
            .OrderBy(r => r.AccountType == "EXPENSE" ? 0 : 1).ThenBy(r => r.Code).Select(H).ToList();
        var receipt = heads.Where(r => NotBank(r) && r.AccountType is "INCOME" or "ASSET" or "LIABILITY")
            .OrderBy(r => r.AccountType == "INCOME" ? 0 : 1).ThenBy(r => r.Code).Select(H).ToList();
        var journal = heads.Select(H).ToList();

        var funds = await FundsAsync(conn, null, ctx);
        var day = await conn.QuerySingleOrDefaultAsync<DateOnly?>(
            "SELECT business_date FROM business_day WHERE branch_id = @b AND state = 'OPEN'", new { b = ctx.BranchId });
        return new ManualVoucherOptions(payment, receipt, journal, funds, ctx.Can("txn.approve"), day);
    }

    /// <summary>
    /// Funds the user may use: their own drawer; managers also the main safe and every drawer at the branch.
    /// Banks are open to everyone (a clerk's bank entry still goes to the manager for approval).
    /// </summary>
    private static async Task<List<FundOption>> FundsAsync(NpgsqlConnection conn, NpgsqlTransaction? tx, RequestContext ctx)
    {
        var manager = ctx.Can("txn.approve");
        var drawers = await conn.QueryAsync<(string AccountNo, string OwnerName, long UserId, decimal Balance)>(
            """
            SELECT s.account_no, s.owner_name, s.user_id, coalesce(ab.balance, 0)
              FROM sub_account s LEFT JOIN account_balance ab ON ab.sub_account_id = s.id
             WHERE s.owner_type = 'TELLER' AND s.branch_id = @b AND s.status = 'ACTIVE'
             ORDER BY (s.user_id = @u) DESC, s.account_no
            """, new { b = ctx.BranchId, u = ctx.UserId }, tx);
        var ledgers = await conn.QueryAsync<(string Code, string NameEn, string NameKn, decimal Balance)>(
            """
            SELECT g.code, g.name_en, g.name_kn,
                   coalesce((SELECT sum(vl.debit - vl.credit) FROM voucher_line vl JOIN voucher v ON v.id = vl.voucher_id
                              WHERE vl.gl_code = g.code AND v.branch_id = @b), 0)
              FROM gl_account g
             WHERE g.is_active AND g.level = 3 AND (g.code = '3101' OR g.parent_code = '3200')
             ORDER BY g.code
            """, new { b = ctx.BranchId }, tx);

        var funds = new List<FundOption>();
        foreach (var d in drawers)
        {
            if (d.UserId == ctx.UserId)
                funds.Add(new FundOption("DRAWER", "DRAWER", "My cash drawer", "ನನ್ನ ನಗದು ಪೆಟ್ಟಿಗೆ", d.AccountNo, d.Balance));
            else if (manager)
                funds.Add(new FundOption("DRAWER:" + d.AccountNo, "DRAWER", $"Cash drawer - {d.OwnerName}", $"ನಗದು ಪೆಟ್ಟಿಗೆ - {d.OwnerName}", d.AccountNo, d.Balance));
        }
        foreach (var l in ledgers)
        {
            if (l.Code == "3101") { if (manager) funds.Add(new FundOption("SAFE", "SAFE", l.NameEn, l.NameKn, null, l.Balance)); }
            else funds.Add(new FundOption("BANK:" + l.Code, "BANK", l.NameEn, l.NameKn, null, l.Balance));
        }
        return funds;
    }

    // ------------------------------------------------------------------ entry

    public static async Task<ManualVoucherResult> SubmitAsync(NpgsqlConnection conn, RequestContext ctx, ManualVoucherInput input)
    {
        ctx.Require("txn.post");
        return await conn.InTransactionAsync(async tx =>
        {
            var plan = await PlanAsync(conn, tx, ctx, input);
            await LedgerService.OpenDayAsync(conn, tx, ctx.BranchId);

            if (!ctx.Can("txn.approve"))
            {
                // Same key twice returns the same pending request
                var existing = await conn.QuerySingleOrDefaultAsync<long?>(
                    "SELECT id FROM txn_request WHERE payload->>'idempotencyKey' = @key", new { key = input.IdempotencyKey }, tx);
                if (existing is { } id) return new ManualVoucherResult("PENDING_APPROVAL", null, null, id, plan.Total);
                var requestId = await conn.ExecuteScalarAsync<long>(
                    """
                    INSERT INTO txn_request (branch_id, kind, payload, amount, reason, maker_id)
                    VALUES (@branchId, @kind, @payload::jsonb, @amount, @reason, @makerId) RETURNING id
                    """, new
                    {
                        branchId = ctx.BranchId, kind = RequestKind,
                        payload = JsonSerializer.Serialize(new StoredRequest(input, plan.Lines), Json),
                        amount = plan.Total, reason = plan.Narration, makerId = ctx.UserId,
                    }, tx);
                await Audit.WriteAsync(conn, tx, ctx, "APPROVAL_REQUESTED", "txn_request", requestId.ToString(),
                    new { kind = input.Kind, amount = plan.Total, party = plan.Party, text = plan.Narration });
                return new ManualVoucherResult("PENDING_APPROVAL", null, null, requestId, plan.Total);
            }

            var voucher = await PostPlanAsync(conn, tx, ctx.BranchId, plan, input, ctx.UserId, checkerId: null, requestId: null);
            if (!voucher.Replayed)
                await Audit.WriteAsync(conn, tx, ctx, "VOUCHER_POSTED", "voucher", voucher.VoucherNo,
                    new { kind = input.Kind, amount = plan.Total, party = plan.Party, text = plan.Narration });
            return new ManualVoucherResult("POSTED", voucher.Id, voucher.VoucherNo, null, plan.Total);
        });
    }

    /// <summary>Called by the approvals screen: checks the request again as it stands today, then posts it.</summary>
    public static async Task<PostedVoucher> ApproveAsync(NpgsqlConnection conn, NpgsqlTransaction tx, RequestContext checker,
        long requestId, string payload, long makerId)
    {
        var stored = JsonSerializer.Deserialize<StoredRequest>(payload, Json)!;
        // Plan as the maker would: their own drawer, their own permissions on funds
        var makerCtx = await MakerContextAsync(conn, tx, makerId, checker);
        var plan = await PlanAsync(conn, tx, makerCtx, stored.Input);
        var voucher = await PostPlanAsync(conn, tx, checker.BranchId, plan, stored.Input, makerId, checker.UserId, requestId);
        await Audit.WriteAsync(conn, tx, checker, "VOUCHER_POSTED", "voucher", voucher.VoucherNo,
            new { kind = stored.Input.Kind, amount = plan.Total, party = plan.Party, text = plan.Narration });
        return voucher;
    }

    private static async Task<PostedVoucher> PostPlanAsync(NpgsqlConnection conn, NpgsqlTransaction tx, short branchId, Plan plan,
        ManualVoucherInput input, long makerId, long? checkerId, long? requestId)
    {
        var day = await LedgerService.OpenDayAsync(conn, tx, branchId);
        var (type, evt) = input.Kind switch
        {
            "PAYMENT" => (VoucherTypes.Payment, "JV_PAYMENT"),
            "RECEIPT" => (VoucherTypes.Receipt, "JV_RECEIPT"),
            "TRANSFER" => (VoucherTypes.Contra, "JV_CONTRA"),
            _ => (VoucherTypes.Transfer, "JV_JOURNAL"),
        };
        var voucher = await LedgerService.PostAsync(conn, tx, branchId, day, type, evt, plan.Narration, input.IdempotencyKey,
            makerId, plan.Lines, checkerId);
        if (!voucher.Replayed)
        {
            var notes = plan.Notes.Count == 0 ? null : JsonSerializer.Serialize(plan.Notes, Json);
            await conn.ExecuteAsync(
                """
                INSERT INTO voucher_detail (voucher_id, kind, party, reference_no, payment_mode, instrument_no, line_notes, request_id)
                VALUES (@id, @kind, @party, @refNo, @mode, @instrument, @notes::jsonb, @requestId)
                """, new
                {
                    id = voucher.Id, kind = input.Kind, party = plan.Party, refNo = Clean(input.ReferenceNo), mode = plan.Mode,
                    instrument = Clean(input.InstrumentNo), notes, requestId,
                }, tx);
        }
        return voucher;
    }

    // ------------------------------------------------------------------ planning and checks

    private sealed record Plan(IReadOnlyList<PostingLine> Lines, decimal Total, string Narration, string? Party, string? Mode,
        List<object> Notes);

    private sealed record StoredRequest(ManualVoucherInput Input, IReadOnlyList<PostingLine> Lines)
    {
        public string IdempotencyKey => Input.IdempotencyKey;
    }

    private sealed record HeadRow(string Code, string NameEn, string NameKn, string GroupCode, string GroupEn, string GroupKn, string AccountType);

    private sealed record Fund(string Key, string Kind, string Gl, string? AccountNo, decimal Balance, string Name);

    private static async Task<Plan> PlanAsync(NpgsqlConnection conn, NpgsqlTransaction tx, RequestContext ctx, ManualVoucherInput input)
    {
        var kind = (input.Kind ?? "").Trim().ToUpperInvariant();
        if (!Kinds.Contains(kind)) throw new DomainException("VALIDATION", "kind must be PAYMENT, RECEIPT, TRANSFER or JOURNAL");
        if (string.IsNullOrWhiteSpace(input.IdempotencyKey)) throw new DomainException("VALIDATION", "idempotencyKey is required");
        var narration = Clean(input.Narration);
        if (narration is null || narration.Length < 3) throw new DomainException("VALIDATION", "write the particulars (what this voucher is for)");
        if (narration.Length > 500) throw new DomainException("VALIDATION", "particulars are too long");
        var party = Clean(input.Party);
        if (party is { Length: > 160 }) throw new DomainException("VALIDATION", "name is too long");

        var opts = await conn.QueryAsync<HeadRow>(
            """
            SELECT g.code AS "Code", g.name_en AS "NameEn", g.name_kn AS "NameKn", p.code AS "GroupCode", p.name_en AS "GroupEn",
                   p.name_kn AS "GroupKn", g.account_type AS "AccountType"
              FROM gl_account g JOIN gl_account p ON p.code = g.parent_code
             WHERE g.level = 3 AND g.is_active AND g.allow_manual AND NOT g.is_control AND g.parent_code <> '3100'
            """, transaction: tx);
        var heads = opts.ToDictionary(h => h.Code);
        var funds = (await FundsAsync(conn, tx, ctx)).Select(f => new Fund(f.Key, f.Kind,
            f.Kind switch { "DRAWER" => "3102", "SAFE" => "3101", _ => f.Key[5..] }, f.AccountNo, f.Balance, f.NameEn)).ToList();

        Fund FundFor(string? key, string what) =>
            funds.FirstOrDefault(f => f.Key == key || (f.Kind == "DRAWER" && key == "DRAWER:" + f.AccountNo))
            ?? throw (key == "DRAWER"
                ? new DomainException("NO_CASH_DRAWER", "You have no cash drawer at this branch; ask the manager to assign one", 403)
                : new DomainException("VALIDATION", $"choose where the money is {what}"));
        PostingLine FundLine(Fund f, decimal amount, bool debit) =>
            debit ? PostingLine.Dr(f.Gl, amount, f.AccountNo) : PostingLine.Cr(f.Gl, amount, f.AccountNo);
        string? ModeFor(Fund f)
        {
            if (f.Kind != "BANK") return "CASH";
            var mode = (input.PaymentMode ?? "").Trim().ToUpperInvariant();
            if (!Modes.Contains(mode) || mode == "CASH") throw new DomainException("VALIDATION", "choose how the bank paid or received: cheque, NEFT, UPI or other");
            return mode;
        }
        void EnoughCash(Fund f, decimal amount)
        {
            if (f.Kind != "BANK" && f.Balance < amount)
                throw new DomainException("INSUFFICIENT_BALANCE", $"{f.Name} holds {f.Balance:0.00}; it cannot pay {amount:0.00}");
        }

        var lines = new List<PostingLine>();
        var notes = new List<object>();
        string? mode = null;
        decimal total;

        switch (kind)
        {
            case "PAYMENT":
            case "RECEIPT":
            {
                var rows = input.Lines ?? [];
                if (rows.Count is < 1 or > 20) throw new DomainException("VALIDATION", "add between 1 and 20 account heads");
                var fund = FundFor(input.Fund, kind == "PAYMENT" ? "paid from" : "received into");
                foreach (var r in rows)
                {
                    if (!heads.TryGetValue(r.GlCode ?? "", out var h) || h.GroupCode == "3200"
                        || (kind == "PAYMENT" && h.AccountType == "INCOME") || (kind == "RECEIPT" && h.AccountType == "EXPENSE"))
                        throw new DomainException("VALIDATION", $"account head {r.GlCode} cannot be used here");
                    var amount = Money(r.Amount);
                    lines.Add(kind == "PAYMENT" ? PostingLine.Dr(h.Code, amount) : PostingLine.Cr(h.Code, amount));
                    if (Clean(r.Note) is { } note) notes.Add(new { gl = h.Code, note });
                }
                total = lines.Sum(l => l.Debit ?? l.Credit ?? 0);
                if (kind == "PAYMENT") EnoughCash(fund, total);
                lines.Add(FundLine(fund, total, debit: kind == "RECEIPT"));
                mode = ModeFor(fund);
                break;
            }
            case "TRANSFER":
            {
                var from = FundFor(input.Fund, "taken from");
                var to = FundFor(input.ToFund, "put into");
                if (from.Key == to.Key) throw new DomainException("VALIDATION", "choose two different places");
                total = Money(input.Amount);
                EnoughCash(from, total);
                lines.Add(FundLine(to, total, debit: true));
                lines.Add(FundLine(from, total, debit: false));
                mode = from.Kind == "BANK" || to.Kind == "BANK" ? ModeFor(from.Kind == "BANK" ? from : to) : "CASH";
                break;
            }
            default:
            {
                var rows = input.Lines ?? [];
                if (rows.Count is < 2 or > 30) throw new DomainException("VALIDATION", "a journal needs between 2 and 30 lines");
                foreach (var r in rows)
                {
                    if (!heads.TryGetValue(r.GlCode ?? "", out var h)) throw new DomainException("VALIDATION", $"account head {r.GlCode} cannot be used here");
                    var dr = r.Debit is > 0; var cr = r.Credit is > 0;
                    if (dr == cr) throw new DomainException("VALIDATION", "each journal line has either a debit or a credit");
                    lines.Add(dr ? PostingLine.Dr(h.Code, Money(r.Debit)) : PostingLine.Cr(h.Code, Money(r.Credit)));
                    if (Clean(r.Note) is { } note) notes.Add(new { gl = h.Code, note });
                }
                var debits = lines.Sum(l => l.Debit ?? 0);
                var credits = lines.Sum(l => l.Credit ?? 0);
                if (debits != credits)
                    throw new DomainException("UNBALANCED", $"Debits {debits:0.00} and credits {credits:0.00} must be equal");
                total = debits;
                break;
            }
        }
        return new Plan(lines, total, narration, party, mode, notes);
    }

    private static async Task<RequestContext> MakerContextAsync(NpgsqlConnection conn, NpgsqlTransaction tx, long makerId, RequestContext checker)
    {
        var perms = await conn.QuerySingleOrDefaultAsync<string>(
            """
            SELECT array_to_string(r.permissions, ',') FROM user_branch_role ubr JOIN app_role r ON r.code = ubr.role_code
             WHERE ubr.user_id = @makerId AND ubr.branch_id = @b
            """, new { makerId, b = checker.BranchId }, tx) ?? "";
        return checker with { UserId = makerId, Permissions = perms.Split(',', StringSplitOptions.RemoveEmptyEntries).ToHashSet() };
    }

    private static decimal Money(decimal? amount)
    {
        if (amount is not { } a || a <= 0 || decimal.Round(a, 2) != a)
            throw new DomainException("INVALID_AMOUNT", "Enter an amount above zero with at most two decimals");
        if (a > 100_000_000) throw new DomainException("INVALID_AMOUNT", "Amount is too large");
        return a;
    }

    private static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}

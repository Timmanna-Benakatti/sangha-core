using System.Text.Json;
using Dapper;
using Npgsql;
using Sangha.Core.Common;
using Sangha.Core.Data;
using Sangha.Core.Ledger;

namespace Sangha.Core.Loans;

public sealed record GoldScheme(string Code, string NameEn, string NameKn, decimal Rate, decimal PenalRate, int MaxMonths, decimal MaxLtv,
    decimal? PerGramCap, decimal MinAmount, decimal? MaxAmount, decimal ProcessingPct, decimal ProcessingMin, decimal AppraisalFee,
    int MinInterestDays, bool IsActive, int Sort);

public sealed record GoldRateEntry(long Id, DateOnly EffectiveOn, decimal Rate22k, string? Note, string SetBy, DateTime SetAt);
public sealed record GoldRateInput(decimal Rate22k, DateOnly? EffectiveOn, string? Note);

public sealed record GoldItemInput(string Kind, string? Description, int Pieces, decimal GrossWeight, decimal Deduction, decimal Carat);
public sealed record GoldItem(int Seq, string Kind, string? Description, int Pieces, decimal GrossWeight, decimal Deduction, decimal NetWeight,
    decimal Carat, decimal FineWeight, decimal Value);

public sealed record GoldQuoteInput(string SchemeCode, IReadOnlyList<GoldItemInput> Items, decimal? Amount, int? Months);
public sealed record GoldQuote(string SchemeCode, decimal GoldRate, DateOnly RateDate, IReadOnlyList<GoldItem> Items, decimal GrossWeight,
    decimal NetWeight, decimal FineWeight, decimal GoldValue, decimal LtvLimit, decimal? PerGramLimit, decimal? SchemeLimit, decimal Eligible,
    decimal? Amount, decimal ProcessingFee, decimal AppraisalFee, decimal NetPayout, decimal Rate, decimal PenalRate, int Months, DateOnly DueDate,
    decimal MonthlyInterest, decimal? Ltv, int MinInterestDays, string? Problem);

public sealed record GoldOpenInput(long MemberId, string SchemeCode, decimal Amount, int? Months, IReadOnlyList<GoldItemInput> Items,
    string DisburseTo, string? PacketNo, string? Appraiser, string? Remarks, string IdempotencyKey, IReadOnlyList<GoldPhotoInput>? Photos = null);
public sealed record GoldPhotoInput(string ContentType, string Base64, string? Caption);
public sealed record GoldPhoto(int Seq, string Stage, string? Caption, string TakenBy, DateTime TakenAt);
public sealed record NextPacket(string PacketNo);
public sealed record GoldOpenResult(long Id, string Status, string? AccountNo, long? RequestId, long? VoucherId, string? VoucherNo);

public sealed record GoldPayInput(decimal Amount, string Via, string IdempotencyKey);
public sealed record GoldCloseInput(string Via, string? ReleasedTo, string IdempotencyKey, IReadOnlyList<GoldPhotoInput>? Photos = null);
public sealed record GoldPayResult(long VoucherId, string VoucherNo, decimal Penal, decimal Interest, decimal Principal, decimal Outstanding, bool Closed);

public sealed record GoldTxn(long VoucherId, string VoucherNo, DateTimeOffset PostedAt, DateOnly BusinessDate, string Kind, decimal Principal,
    decimal Interest, decimal Penal, decimal Fees, string? Via, string? ViaAccountNo, string? Narration, string By, bool Reversed);

public sealed record GoldLoanView(long Id, string? AccountNo, string Status, long MemberId, string MemberNo, string MemberName, string? MemberNameKn,
    string SchemeCode, string SchemeNameEn, string SchemeNameKn, DateOnly AppliedOn, DateOnly? SanctionedOn, DateOnly? DueDate, int Months,
    decimal Principal, decimal Outstanding, decimal Rate, decimal PenalRate, int MinInterestDays, decimal GoldRate, decimal GrossWeight,
    decimal NetWeight, decimal FineWeight, decimal GoldValue, decimal Eligible, decimal ProcessingFee, decimal AppraisalFee, string DisburseTo,
    string? DisburseAccountNo, string? PacketNo, string? Appraiser, string? Remarks, decimal InterestPaid, decimal PenalPaid, DateOnly? ClosedOn,
    string? ReleasedTo, DateTime? ReleasedAt, long? RequestId, long? OpenVoucherId, string? OpenVoucherNo, long? CloseVoucherId, string? CloseVoucherNo,
    string CreatedBy, string? SanctionedBy, string BranchCode, DateOnly BusinessDate, decimal? TodayGoldRate, decimal? TodayValue, decimal? LtvNow,
    GoldDues? Dues, GoldDues? ClosingDues, IReadOnlyList<GoldItem> Items, IReadOnlyList<GoldTxn> Transactions, IReadOnlyList<GoldPhoto> Photos);

public sealed record GoldListQuery(string? View = null, string? Q = null, long? MemberId = null, DateOnly? From = null, DateOnly? To = null,
    string? Scheme = null, int? Days = null);
public sealed record GoldListItem(long Id, string? AccountNo, long MemberId, string MemberNo, string MemberName, string? MemberNameKn,
    string SchemeCode, string SchemeNameEn, string SchemeNameKn, string Status, DateOnly AppliedOn, DateOnly? SanctionedOn, DateOnly? DueDate,
    decimal Principal, decimal Outstanding, decimal Rate, decimal NetWeight, decimal FineWeight, string? PacketNo, DateOnly? ClosedOn,
    decimal InterestPaid, string CreatedBy, string? ReleasedTo);
public sealed record GoldListResult(IReadOnlyList<GoldListItem> Items, int Count, decimal TotalPrincipal, decimal TotalOutstanding,
    decimal TotalNetWeight, DateOnly BusinessDate, int Days, int Active, int Pending, int Overdue, int DueSoon, int Closed,
    decimal ActiveOutstanding, decimal ActiveNetWeight, decimal? TodayGoldRate, DateOnly? TodayRateDate);

/// <summary>
/// Gold loans: valuing the ornaments against the day's gold rate, sanctioning (by the manager, or on approval
/// when a clerk or cashier enters the loan), collecting interest and part payments, and closing with the
/// ornaments handed back.
/// </summary>
public static class GoldLoanService
{
    public const string LoanGl = "3401", InterestGl = "4101", PenalGl = "4201", ProcessingGl = "4402", AppraisalGl = "4403", CashGl = "3102";
    public const string RequestKind = "GOLD_LOAN";
    public static readonly string[] Kinds = ["CHAIN", "NECKLACE", "MANGALSUTRA", "BANGLE", "BRACELET", "RING", "EARRING", "NOSE_RING", "ANKLET", "PENDANT", "COIN", "OTHER"];

    // ------------------------------------------------------------------ schemes and gold rate

    public static async Task<IReadOnlyList<GoldScheme>> SchemesAsync(NpgsqlConnection conn, NpgsqlTransaction? tx = null) =>
        (await conn.QueryAsync<GoldScheme>(
            """
            SELECT code AS "Code", name_en AS "NameEn", name_kn AS "NameKn", rate AS "Rate", penal_rate AS "PenalRate", max_months::int AS "MaxMonths",
                   max_ltv AS "MaxLtv", per_gram_cap AS "PerGramCap", min_amount AS "MinAmount", max_amount AS "MaxAmount",
                   processing_pct AS "ProcessingPct", processing_min AS "ProcessingMin", appraisal_fee AS "AppraisalFee",
                   min_interest_days::int AS "MinInterestDays", is_active AS "IsActive", sort::int AS "Sort"
              FROM gold_loan_scheme ORDER BY sort, code
            """, transaction: tx)).ToList();

    public static async Task<GoldScheme> SaveSchemeAsync(NpgsqlConnection conn, RequestContext ctx, string? code, GoldScheme s)
    {
        ctx.Require("settings.edit");
        var errors = new List<string>();
        var newCode = (code ?? s.Code ?? "").Trim().ToUpperInvariant();
        if (!System.Text.RegularExpressions.Regex.IsMatch(newCode, "^[A-Z0-9]{2,10}$")) errors.Add("code must be 2 to 10 capital letters or digits");
        if (string.IsNullOrWhiteSpace(s.NameEn) || string.IsNullOrWhiteSpace(s.NameKn)) errors.Add("names are required");
        if (s.Rate is <= 0 or >= 36) errors.Add("rate must be between 0 and 36");
        if (s.PenalRate is < 0 or >= 12) errors.Add("penal rate must be 0 to 12");
        if (s.MaxMonths is < 1 or > 36) errors.Add("period must be 1 to 36 months");
        if (s.MaxLtv is <= 0 or > 90) errors.Add("loan to value must be above 0 and at most 90%");
        if (s.PerGramCap is <= 0) errors.Add("the per-gram limit must be above zero, or left empty");
        if (s.MinAmount <= 0 || s.MaxAmount is { } mx && mx < s.MinAmount) errors.Add("amounts: minimum above zero, maximum not below minimum");
        if (s.ProcessingPct is < 0 or > 5 || s.ProcessingMin < 0 || s.AppraisalFee < 0) errors.Add("fees are out of range");
        if (s.MinInterestDays is < 0 or > 90) errors.Add("minimum interest days must be 0 to 90");
        if (errors.Count > 0) throw new DomainException("VALIDATION", string.Join("; ", errors));

        await conn.InTransactionAsync(async tx =>
        {
            var before = (await SchemesAsync(conn, tx)).FirstOrDefault(x => x.Code == newCode);
            if (code is null && before is not null) throw DomainException.Conflict("SCHEME_EXISTS", "A scheme with this code already exists");
            if (code is not null && before is null) throw DomainException.NotFound("Scheme");
            await conn.ExecuteAsync(
                """
                INSERT INTO gold_loan_scheme (code, name_en, name_kn, rate, penal_rate, max_months, max_ltv, per_gram_cap, min_amount, max_amount,
                                              processing_pct, processing_min, appraisal_fee, min_interest_days, is_active, sort)
                VALUES (@Code, @NameEn, @NameKn, @Rate, @PenalRate, @MaxMonths, @MaxLtv, @PerGramCap, @MinAmount, @MaxAmount,
                        @ProcessingPct, @ProcessingMin, @AppraisalFee, @MinInterestDays, @IsActive, @Sort)
                ON CONFLICT (code) DO UPDATE SET name_en = EXCLUDED.name_en, name_kn = EXCLUDED.name_kn, rate = EXCLUDED.rate,
                    penal_rate = EXCLUDED.penal_rate, max_months = EXCLUDED.max_months, max_ltv = EXCLUDED.max_ltv,
                    per_gram_cap = EXCLUDED.per_gram_cap, min_amount = EXCLUDED.min_amount, max_amount = EXCLUDED.max_amount,
                    processing_pct = EXCLUDED.processing_pct, processing_min = EXCLUDED.processing_min, appraisal_fee = EXCLUDED.appraisal_fee,
                    min_interest_days = EXCLUDED.min_interest_days, is_active = EXCLUDED.is_active, sort = EXCLUDED.sort
                """, s with { Code = newCode, NameEn = s.NameEn.Trim(), NameKn = s.NameKn.Trim(), Sort = Math.Clamp(s.Sort, 0, 999) }, tx);
            await Audit.WriteAsync(conn, tx, ctx, "SETTING_CHANGED", "gold_loan_scheme", newCode, new
            {
                section = "GOLD_SCHEME", target = $"{s.NameEn.Trim()} ({newCode})",
                before = before is null ? null : (object)new { rate = before.Rate, ltv = before.MaxLtv, perGram = before.PerGramCap, active = before.IsActive },
                after = new { rate = s.Rate, ltv = s.MaxLtv, perGram = s.PerGramCap, active = s.IsActive },
            });
            return 0;
        });
        return (await SchemesAsync(conn)).First(x => x.Code == newCode);
    }

    public static async Task<IReadOnlyList<GoldRateEntry>> RatesAsync(NpgsqlConnection conn, RequestContext ctx)
    {
        ctx.Require("member.view");
        return (await conn.QueryAsync<GoldRateEntry>(
            """
            SELECT r.id AS "Id", r.effective_on AS "EffectiveOn", r.rate_22k AS "Rate22k", r.note AS "Note",
                   coalesce(u.full_name, u.username) AS "SetBy", r.set_at AS "SetAt"
              FROM gold_rate r JOIN app_user u ON u.id = r.set_by ORDER BY r.effective_on DESC LIMIT 60
            """)).ToList();
    }

    /// <summary>Sets the gold rate from a day (today by default). The manager does this; a later entry for the same day replaces it.</summary>
    public static async Task<GoldRateEntry> SetRateAsync(NpgsqlConnection conn, RequestContext ctx, GoldRateInput req)
    {
        if (!ctx.Can("loan.sanction") && !ctx.Can("settings.edit")) throw DomainException.Forbidden("Only the manager sets the gold rate");
        if (req.Rate22k is < 1000 or > 100000) throw new DomainException("VALIDATION", "the rate per gram of 22 carat looks wrong");
        var day = await DayAsync(conn, null, ctx.BranchId);
        var on = req.EffectiveOn ?? day;
        if (on > day.AddDays(1)) throw new DomainException("VALIDATION", "the rate can be set for today or tomorrow, not further ahead");
        await conn.InTransactionAsync(async tx =>
        {
            var before = await RateOnAsync(conn, tx, on);
            await conn.ExecuteAsync(
                """
                INSERT INTO gold_rate (effective_on, rate_22k, note, set_by) VALUES (@on, @rate, @note, @by)
                ON CONFLICT (effective_on) DO UPDATE SET rate_22k = EXCLUDED.rate_22k, note = EXCLUDED.note, set_by = EXCLUDED.set_by, set_at = now()
                """, new { on, rate = req.Rate22k, note = string.IsNullOrWhiteSpace(req.Note) ? null : req.Note.Trim(), by = ctx.UserId }, tx);
            await Audit.WriteAsync(conn, tx, ctx, "GOLD_RATE_SET", "gold_rate", on.ToString("yyyy-MM-dd"),
                new { before = before?.Rate, after = req.Rate22k, on = on.ToString("dd-MM-yyyy") });
            return 0;
        });
        return (await RatesAsync(conn, ctx)).First(r => r.EffectiveOn == on);
    }

    private static Task<(decimal Rate, DateOnly On)?> RateOnAsync(NpgsqlConnection conn, NpgsqlTransaction? tx, DateOnly day) =>
        conn.QuerySingleOrDefaultAsync<(decimal Rate, DateOnly On)?>(
            "SELECT rate_22k, effective_on FROM gold_rate WHERE effective_on <= @day ORDER BY effective_on DESC LIMIT 1", new { day }, tx);

    // ------------------------------------------------------------------ valuation

    public static async Task<GoldQuote> QuoteAsync(NpgsqlConnection conn, RequestContext ctx, GoldQuoteInput req)
    {
        ctx.Require("member.view");
        var day = await DayAsync(conn, null, ctx.BranchId);
        return await BuildQuoteAsync(conn, null, req, day);
    }

    private static async Task<GoldQuote> BuildQuoteAsync(NpgsqlConnection conn, NpgsqlTransaction? tx, GoldQuoteInput req, DateOnly day)
    {
        var s = (await SchemesAsync(conn, tx)).FirstOrDefault(x => x.Code == req.SchemeCode && x.IsActive)
                ?? throw new DomainException("VALIDATION", "choose an active gold loan scheme");
        var rate = await RateOnAsync(conn, tx, day)
                   ?? throw new DomainException("GOLD_RATE_MISSING", "Set today's gold rate first (Settings › Gold loans)");
        if (req.Items is null || req.Items.Count == 0) throw new DomainException("VALIDATION", "add at least one ornament");
        if (req.Items.Count > 40) throw new DomainException("VALIDATION", "at most 40 ornaments in one loan");

        var items = new List<GoldItem>();
        var seq = 0;
        foreach (var i in req.Items)
        {
            seq++;
            if (!Kinds.Contains(i.Kind)) throw new DomainException("VALIDATION", $"ornament {seq}: choose the kind of ornament");
            if (i.Pieces is < 1 or > 99) throw new DomainException("VALIDATION", $"ornament {seq}: pieces must be 1 to 99");
            if (i.GrossWeight is <= 0 or > 2000) throw new DomainException("VALIDATION", $"ornament {seq}: enter the weight in grams");
            if (i.Deduction < 0 || i.Deduction >= i.GrossWeight) throw new DomainException("VALIDATION", $"ornament {seq}: the deduction must be less than the weight");
            if (i.Carat is < 14 or > 24) throw new DomainException("VALIDATION", $"ornament {seq}: purity must be 14 to 24 carat");
            var gross = GoldMath.Round3(i.GrossWeight);
            var ded = GoldMath.Round3(i.Deduction);
            var net = gross - ded;
            var fine = GoldMath.FineWeight(net, i.Carat);
            items.Add(new GoldItem(seq, i.Kind, string.IsNullOrWhiteSpace(i.Description) ? null : i.Description.Trim(), i.Pieces, gross, ded, net,
                i.Carat, fine, GoldMath.Round(fine * rate.Rate)));
        }
        var fineWeight = items.Sum(i => i.FineWeight);
        var value = items.Sum(i => i.Value);
        var eligible = GoldMath.Eligible(value, s.MaxLtv, fineWeight, s.PerGramCap, s.MaxAmount);
        var months = Math.Clamp(req.Months ?? s.MaxMonths, 1, s.MaxMonths);
        string? problem = null;
        decimal? amount = req.Amount;
        if (amount is { } a)
        {
            if (a < s.MinAmount) problem = $"The smallest loan in this scheme is ₹{s.MinAmount:0}";
            else if (a > eligible) problem = $"This gold allows at most ₹{eligible:0}";
            else if (a != Math.Floor(a)) problem = "Lend in whole rupees";
        }
        else if (eligible < s.MinAmount) problem = $"This gold allows only ₹{eligible:0}; the smallest loan is ₹{s.MinAmount:0}";
        var lend = amount ?? eligible;
        var processing = GoldMath.ProcessingFee(lend, s.ProcessingPct, s.ProcessingMin);
        var net0 = lend - processing - s.AppraisalFee;
        if (problem is null && net0 <= 0) problem = "The fees are more than the loan";
        return new GoldQuote(s.Code, rate.Rate, rate.On, items, items.Sum(i => i.GrossWeight), items.Sum(i => i.NetWeight), fineWeight,
            value, Math.Floor(value * s.MaxLtv / 100m), s.PerGramCap is { } cap ? Math.Floor(fineWeight * cap) : null, s.MaxAmount, eligible,
            amount, processing, s.AppraisalFee, net0, s.Rate, s.PenalRate, months, day.AddMonths(months),
            GoldMath.SimpleInterest(lend, s.Rate, 30), value > 0 ? Math.Round(lend / value * 100m, 2) : null, s.MinInterestDays, problem);
    }

    // ------------------------------------------------------------------ apply and sanction

    /// <summary>
    /// Enters a gold loan. A manager (loan.sanction) sanctions and pays it at once; anyone else's entry waits
    /// on the approvals page, and is paid from their own cash drawer (or into the member's savings) when approved.
    /// </summary>
    public static async Task<GoldOpenResult> OpenAsync(NpgsqlConnection conn, RequestContext ctx, GoldOpenInput req)
    {
        ctx.Require("txn.post");
        if (string.IsNullOrWhiteSpace(req.IdempotencyKey)) throw new DomainException("VALIDATION", "idempotencyKey is required");
        if (req.DisburseTo is not ("CASH" or "SB")) throw new DomainException("VALIDATION", "pay the loan in cash or into the member's savings");
        return await conn.InTransactionAsync(async tx =>
        {
            var existing = await conn.QuerySingleOrDefaultAsync<(long Id, string Status)?>(
                "SELECT l.id, l.status FROM gold_loan l LEFT JOIN txn_request r ON r.id = l.request_id LEFT JOIN voucher v ON v.id = l.open_voucher_id " +
                "WHERE r.payload->>'idempotencyKey' = @k OR v.idempotency_key = @k LIMIT 1", new { k = req.IdempotencyKey }, tx);
            if (existing is { } e) return await ResultAsync(conn, tx, e.Id);

            var day = await LedgerService.OpenDayAsync(conn, tx, ctx.BranchId);
            var member = await conn.QuerySingleOrDefaultAsync<(long Id, string NameEn, string Status, short Branch)>(
                "SELECT id, name_en, status, home_branch_id FROM member WHERE id = @id FOR UPDATE", new { id = req.MemberId }, tx);
            if (member.NameEn is null) throw DomainException.NotFound("Member");
            if (member.Status != "ACTIVE") throw DomainException.Conflict("MEMBER_NOT_ACTIVE", "This member is not active");
            if (member.Branch != ctx.BranchId) throw new DomainException("OTHER_BRANCH_MEMBER", "Give the loan at the member's home branch");

            var q = await BuildQuoteAsync(conn, tx, new GoldQuoteInput(req.SchemeCode, req.Items, req.Amount, req.Months), day);
            if (q.Problem is not null) throw new DomainException("NOT_ELIGIBLE", q.Problem);
            var scheme = (await SchemesAsync(conn, tx)).First(x => x.Code == q.SchemeCode);
            var photos = ParsePhotos(req.Photos, required: true);
            // Every pledge goes into a numbered packet; when none is typed the next free number is used
            var packet = string.IsNullOrWhiteSpace(req.PacketNo) ? await NextPacketNoAsync(conn, tx, ctx.BranchId) : req.PacketNo.Trim().ToUpperInvariant();
            if (packet.Length > 30) throw new DomainException("VALIDATION", "packet number is too long");
            if (await conn.ExecuteScalarAsync<bool>(
                    "SELECT EXISTS (SELECT 1 FROM gold_loan WHERE branch_id = @b AND packet_no = @packet AND status IN ('PENDING','ACTIVE'))",
                    new { b = ctx.BranchId, packet }, tx))
                throw DomainException.Conflict("PACKET_IN_USE", $"Packet {packet} already holds gold for another loan");

            long? sbId = null;
            if (req.DisburseTo == "SB")
            {
                sbId = await conn.QuerySingleOrDefaultAsync<long?>(
                    """
                    SELECT s.id FROM sub_account s JOIN product p ON p.id = s.product_id
                     WHERE s.member_id = @m AND p.kind = 'SAVINGS' AND s.status = 'ACTIVE' ORDER BY s.id LIMIT 1
                    """, new { m = member.Id }, tx) ?? throw new DomainException("VALIDATION", "the member has no active savings account");
            }
            // Cash is paid from the drawer of whoever enters the loan; it must hold enough now, and is checked again when paid
            string? drawer = req.DisburseTo == "CASH" ? await LedgerService.DrawerAsync(conn, tx, ctx.UserId, ctx.BranchId) : null;
            if (drawer is not null) await EnsureDrawerHoldsAsync(conn, tx, drawer, q.NetPayout);

            var id = await conn.ExecuteScalarAsync<long>(
                """
                INSERT INTO gold_loan (branch_id, scheme_code, member_id, applied_on, months, principal, rate, penal_rate, min_interest_days, gold_rate,
                                       gross_weight, net_weight, fine_weight, gold_value, eligible, processing_fee, appraisal_fee,
                                       disburse_to, disburse_account_id, packet_no, appraiser, remarks, created_by)
                VALUES (@b, @scheme, @member, @day, @months, @amount, @rate, @penal, @minDays, @goldRate, @gross, @net, @fine, @value, @eligible,
                        @processing, @appraisal, @to, @sbId, @packet, @appraiser, @remarks, @by)
                RETURNING id
                """, new
                {
                    b = ctx.BranchId, scheme = q.SchemeCode, member = member.Id, day, months = q.Months, amount = req.Amount, rate = q.Rate, penal = q.PenalRate,
                    minDays = scheme.MinInterestDays, goldRate = q.GoldRate, gross = q.GrossWeight, net = q.NetWeight, fine = q.FineWeight,
                    value = q.GoldValue, eligible = q.Eligible, processing = q.ProcessingFee, appraisal = q.AppraisalFee, to = req.DisburseTo,
                    sbId, packet, appraiser = string.IsNullOrWhiteSpace(req.Appraiser) ? null : req.Appraiser.Trim(),
                    remarks = string.IsNullOrWhiteSpace(req.Remarks) ? null : req.Remarks.Trim(), by = ctx.UserId,
                }, tx);
            foreach (var i in q.Items)
                await conn.ExecuteAsync(
                    """
                    INSERT INTO gold_loan_item (loan_id, seq, kind, description, pieces, gross_weight, deduction, net_weight, carat, fine_weight)
                    VALUES (@id, @Seq, @Kind, @Description, @Pieces, @GrossWeight, @Deduction, @NetWeight, @Carat, @FineWeight)
                    """, new { id, i.Seq, i.Kind, i.Description, i.Pieces, i.GrossWeight, i.Deduction, i.NetWeight, i.Carat, i.FineWeight }, tx);
            for (var n = 0; n < photos.Count; n++)
                await InsertPhotoAsync(conn, tx, id, n + 1, photos[n], ctx.UserId);

            if (ctx.Can("loan.sanction"))
            {
                var v = await SanctionAsync(conn, tx, ctx, id, ctx.UserId, drawer, req.IdempotencyKey, day, null);
                return new GoldOpenResult(id, "ACTIVE", v.AccountNo, null, v.Voucher.Id, v.Voucher.VoucherNo);
            }

            var requestId = await conn.ExecuteScalarAsync<long>(
                """
                INSERT INTO txn_request (branch_id, kind, payload, amount, reason, maker_id)
                VALUES (@b, @kind, @payload::jsonb, @amount, @reason, @maker) RETURNING id
                """, new
                {
                    b = ctx.BranchId, kind = RequestKind, amount = req.Amount, maker = ctx.UserId,
                    payload = JsonSerializer.Serialize(new { loanId = id, memberId = member.Id, drawer, idempotencyKey = req.IdempotencyKey }),
                    reason = $"Gold loan: {q.NetWeight:0.000} g net, {q.Items.Count} ornament(s), packet {packet}, {photos.Count} photo(s)",
                }, tx);
            await conn.ExecuteAsync("UPDATE gold_loan SET request_id = @requestId WHERE id = @id", new { requestId, id }, tx);
            await Audit.WriteAsync(conn, tx, ctx, "GOLD_LOAN_APPLIED", "member", member.Id.ToString(),
                new { amount = req.Amount, netWeight = q.NetWeight, packet, requestId });
            return new GoldOpenResult(id, "PENDING", null, requestId, null, null);
        });
    }

    /// <summary>Called from the approvals page for a GOLD_LOAN request: sanctions and pays the loan.</summary>
    public static async Task<PostedVoucher> ApproveAsync(NpgsqlConnection conn, NpgsqlTransaction tx, RequestContext ctx, long requestId, string payload, long makerId)
    {
        ctx.Require("loan.sanction");
        using var doc = JsonDocument.Parse(payload);
        var p = doc.RootElement;
        var loanId = p.GetProperty("loanId").GetInt64();
        var drawer = p.TryGetProperty("drawer", out var d) && d.ValueKind == JsonValueKind.String ? d.GetString() : null;
        var key = p.GetProperty("idempotencyKey").GetString()!;
        var day = await LedgerService.OpenDayAsync(conn, tx, ctx.BranchId);
        var r = await SanctionAsync(conn, tx, ctx, loanId, makerId, drawer, key, day, ctx.UserId);
        return r.Voucher;
    }

    /// <summary>A rejected request returns the gold: the application is closed without any posting.</summary>
    public static Task RejectAsync(NpgsqlConnection conn, NpgsqlTransaction tx, long requestId) =>
        conn.ExecuteAsync("UPDATE gold_loan SET status = 'REJECTED' WHERE request_id = @requestId AND status = 'PENDING'", new { requestId }, tx);

    private static async Task<(PostedVoucher Voucher, string AccountNo)> SanctionAsync(NpgsqlConnection conn, NpgsqlTransaction tx, RequestContext ctx,
        long loanId, long makerId, string? drawer, string key, DateOnly day, long? checkerId)
    {
        var l = await conn.QuerySingleOrDefaultAsync<(long MemberId, string Status, decimal Principal, decimal Processing, decimal Appraisal,
            string DisburseTo, long? SbId, string SchemeCode, int Months, string MemberName, DateOnly AppliedOn)>(
            """
            SELECT l.member_id, l.status, l.principal, l.processing_fee, l.appraisal_fee, l.disburse_to, l.disburse_account_id, l.scheme_code,
                   l.months::int, m.name_en, l.applied_on
              FROM gold_loan l JOIN member m ON m.id = l.member_id
             WHERE l.id = @loanId AND l.branch_id = @b FOR UPDATE OF l
            """, new { loanId, b = ctx.BranchId }, tx);
        if (l.Status is null) throw DomainException.NotFound("Gold loan");
        if (l.Status != "PENDING") throw DomainException.Conflict("NOT_PENDING", $"This loan is already {l.Status}");

        var product = await ProductAsync(conn, tx);
        var subId = await conn.ExecuteScalarAsync<long>(
            """
            INSERT INTO sub_account (account_no, branch_id, owner_type, member_id, product_id, owner_name, control_gl_code, opened_on)
            VALUES (next_account_no(@prefix, @b), @b, 'MEMBER', @memberId, @productId, @owner, @gl, @day) RETURNING id
            """, new { prefix = product.Prefix, b = ctx.BranchId, memberId = l.MemberId, productId = product.Id, owner = l.MemberName, gl = LoanGl, day }, tx);
        var loanNo = await conn.ExecuteScalarAsync<string>("SELECT account_no FROM sub_account WHERE id = @subId", new { subId }, tx);

        var net = l.Principal - l.Processing - l.Appraisal;
        var lines = new List<PostingLine> { PostingLine.Dr(LoanGl, l.Principal, loanNo) };
        if (l.Processing > 0) lines.Add(PostingLine.Cr(ProcessingGl, l.Processing));
        if (l.Appraisal > 0) lines.Add(PostingLine.Cr(AppraisalGl, l.Appraisal));
        if (l.DisburseTo == "CASH")
        {
            if (drawer is null) throw new DomainException("NO_CASH_DRAWER", "There is no cash drawer to pay this loan from");
            await EnsureDrawerHoldsAsync(conn, tx, drawer, net);
            lines.Add(PostingLine.Cr(CashGl, net, drawer));
        }
        else
        {
            var sb = await conn.QuerySingleAsync<(string AccountNo, string Gl)>(
                "SELECT account_no, control_gl_code FROM sub_account WHERE id = @id AND status = 'ACTIVE'", new { id = l.SbId }, tx);
            lines.Add(PostingLine.Cr(sb.Gl, net, sb.AccountNo));
        }
        var voucher = await LedgerService.PostAsync(conn, tx, ctx.BranchId, day, l.DisburseTo == "CASH" ? VoucherTypes.Payment : VoucherTypes.Transfer,
            "GL_DISBURSE", $"Gold loan {loanNo} sanctioned: {l.SchemeCode}, ₹{l.Principal:0.00}", key, makerId, lines, checkerId);

        // The period runs from the day the loan is paid
        var months = l.Months;
        await conn.ExecuteAsync(
            """
            UPDATE gold_loan SET status = 'ACTIVE', sub_account_id = @subId, sanctioned_on = @day, due_date = @due, outstanding = principal,
                   accrued_till = @day, open_voucher_id = @v, sanctioned_by = @by
             WHERE id = @loanId
            """, new { subId, day, due = day.AddMonths(months), v = voucher.Id, by = ctx.UserId, loanId }, tx);
        await Audit.WriteAsync(conn, tx, ctx, "GOLD_LOAN_SANCTIONED", "voucher", voucher.VoucherNo,
            new { AccountNo = loanNo, amount = l.Principal, paid = net, to = l.DisburseTo });
        return (voucher, loanNo!);
    }

    private static async Task<GoldOpenResult> ResultAsync(NpgsqlConnection conn, NpgsqlTransaction tx, long id)
    {
        var r = await conn.QuerySingleAsync<(string Status, string? AccountNo, long? RequestId, long? VoucherId, string? VoucherNo)>(
            """
            SELECT l.status, s.account_no, l.request_id, l.open_voucher_id, v.voucher_no
              FROM gold_loan l LEFT JOIN sub_account s ON s.id = l.sub_account_id LEFT JOIN voucher v ON v.id = l.open_voucher_id WHERE l.id = @id
            """, new { id }, tx);
        return new GoldOpenResult(id, r.Status, r.AccountNo, r.RequestId, r.VoucherId, r.VoucherNo);
    }

    // ------------------------------------------------------------------ payments and closure

    public static async Task<GoldPayResult> PayAsync(NpgsqlConnection conn, RequestContext ctx, long id, GoldPayInput req)
    {
        ctx.Require("txn.post");
        if (req.Amount <= 0 || req.Amount != Math.Round(req.Amount, 2)) throw new DomainException("VALIDATION", "enter the amount paid");
        return await CollectAsync(conn, ctx, id, req.Via, req.IdempotencyKey, closing: false, amount: req.Amount, releasedTo: null, []);
    }

    public static async Task<GoldPayResult> CloseAsync(NpgsqlConnection conn, RequestContext ctx, long id, GoldCloseInput req)
    {
        ctx.Require("txn.post");
        // The handover is photographed: what the member took back, beside what was pledged
        var photos = ParsePhotos(req.Photos, required: true, release: true);
        return await CollectAsync(conn, ctx, id, req.Via, req.IdempotencyKey, closing: true, amount: null, releasedTo: req.ReleasedTo, photos);
    }

    private static async Task<GoldPayResult> CollectAsync(NpgsqlConnection conn, RequestContext ctx, long id, string via, string key, bool closing,
        decimal? amount, string? releasedTo, List<ParsedPhoto> releasePhotos)
    {
        if (string.IsNullOrWhiteSpace(key)) throw new DomainException("VALIDATION", "idempotencyKey is required");
        if (via is not ("CASH" or "SB")) throw new DomainException("VALIDATION", "take the money in cash or from the member's savings");
        return await conn.InTransactionAsync(async tx =>
        {
            var replay = await conn.QuerySingleOrDefaultAsync<(long Id, string No)?>(
                "SELECT id, voucher_no FROM voucher WHERE idempotency_key = @key", new { key }, tx);
            if (replay is { } rp)
            {
                var st = await conn.QuerySingleAsync<(decimal Outstanding, string Status)>("SELECT outstanding, status FROM gold_loan WHERE id = @id", new { id }, tx);
                return new GoldPayResult(rp.Id, rp.No, 0, 0, 0, st.Outstanding, st.Status == "CLOSED");
            }

            var day = await LedgerService.OpenDayAsync(conn, tx, ctx.BranchId);
            var l = await LoadForDuesAsync(conn, tx, id, ctx.BranchId, forUpdate: true);
            if (l.Status != "ACTIVE") throw DomainException.Conflict("NOT_ACTIVE", "This loan is not running");
            var dues = DuesOf(l, day, closing);
            decimal pay;
            if (closing) pay = dues.Total;
            else
            {
                pay = amount!.Value;
                if (pay >= dues.Total)
                    throw new DomainException("USE_CLOSE", $"₹{pay:0.00} clears the loan; use Close loan so the ornaments are handed back");
            }
            var split = GoldMath.Split(pay, dues);

            PostingLine source;
            if (via == "CASH") source = PostingLine.Dr(CashGl, pay, await LedgerService.DrawerAsync(conn, tx, ctx.UserId, ctx.BranchId));
            else
            {
                var sb = await conn.QuerySingleOrDefaultAsync<(long Id, string AccountNo, string Gl, decimal Balance, string Rules)?>(
                    """
                    SELECT s.id, s.account_no, s.control_gl_code, coalesce(ab.balance, 0), p.rules::text
                      FROM sub_account s JOIN product p ON p.id = s.product_id LEFT JOIN account_balance ab ON ab.sub_account_id = s.id
                     WHERE s.member_id = @m AND p.kind = 'SAVINGS' AND s.status = 'ACTIVE' ORDER BY s.id LIMIT 1
                    """, new { m = l.MemberId }, tx) ?? throw new DomainException("VALIDATION", "the member has no active savings account");
                var min = Accounts.SavingsRules.Parse(sb.Rules).MinBalance;
                if (sb.Balance - pay < min)
                    throw new DomainException("MIN_BALANCE", $"Savings would fall to {sb.Balance - pay:0.00}; the minimum balance is {min:0.00}");
                source = PostingLine.Dr(sb.Gl, pay, sb.AccountNo);
            }
            var lines = new List<PostingLine> { source };
            if (split.Penal > 0) lines.Add(PostingLine.Cr(PenalGl, split.Penal));
            if (split.Interest > 0) lines.Add(PostingLine.Cr(InterestGl, split.Interest));
            if (split.Principal > 0) lines.Add(PostingLine.Cr(LoanGl, split.Principal, l.AccountNo));

            var outstanding = l.Outstanding - split.Principal;
            var voucher = await LedgerService.PostAsync(conn, tx, ctx.BranchId, day, via == "CASH" ? VoucherTypes.Receipt : VoucherTypes.Transfer,
                closing ? "GL_CLOSE" : "GL_REPAY",
                closing ? $"Gold loan {l.AccountNo} closed; ornaments returned" : $"Gold loan {l.AccountNo} payment",
                key, ctx.UserId, lines);
            var released = closing ? (string.IsNullOrWhiteSpace(releasedTo) ? l.MemberName : releasedTo.Trim()) : null;
            await conn.ExecuteAsync(
                """
                UPDATE gold_loan SET outstanding = @outstanding, accrued_till = @day, interest_carry = @interestLeft, penal_carry = @penalLeft,
                       interest_paid = interest_paid + @interest, penal_paid = penal_paid + @penal,
                       status = CASE WHEN @closing THEN 'CLOSED' ELSE status END,
                       closed_on = CASE WHEN @closing THEN @day ELSE closed_on END,
                       close_voucher_id = CASE WHEN @closing THEN @v ELSE close_voucher_id END,
                       released_to = CASE WHEN @closing THEN @released ELSE released_to END,
                       released_at = CASE WHEN @closing THEN now() ELSE released_at END
                 WHERE id = @id
                """, new
                {
                    outstanding, day, interestLeft = closing ? 0 : split.InterestLeft, penalLeft = closing ? 0 : split.PenalLeft,
                    interest = split.Interest, penal = split.Penal, closing, v = voucher.Id, released, id,
                }, tx);
            if (closing)
            {
                var next = await conn.ExecuteScalarAsync<int>("SELECT coalesce(max(seq), 0) + 1 FROM gold_loan_photo WHERE loan_id = @id", new { id }, tx);
                for (var n = 0; n < releasePhotos.Count; n++)
                    await InsertPhotoAsync(conn, tx, id, next + n, releasePhotos[n], ctx.UserId, "RELEASE");
            }
            await Audit.WriteAsync(conn, tx, ctx, closing ? "GOLD_LOAN_CLOSED" : "GOLD_LOAN_PAYMENT", "voucher", voucher.VoucherNo, new
            {
                AccountNo = l.AccountNo, amount = pay, principal = split.Principal, interest = split.Interest, penal = split.Penal,
                releasedTo = released, photos = closing ? releasePhotos.Count : (int?)null,
            });
            return new GoldPayResult(voucher.Id, voucher.VoucherNo, split.Penal, split.Interest, split.Principal, outstanding, closing);
        });
    }

    private sealed record DuesRow(long Id, string Status, long MemberId, string MemberName, string? AccountNo, decimal Principal, decimal Outstanding,
        decimal Rate, decimal PenalRate, int MinInterestDays, DateOnly? SanctionedOn, DateOnly? DueDate, DateOnly? AccruedTill, decimal InterestCarry,
        decimal PenalCarry, decimal InterestPaid);

    private static async Task<DuesRow> LoadForDuesAsync(NpgsqlConnection conn, NpgsqlTransaction? tx, long id, short branchId, bool forUpdate) =>
        await conn.QuerySingleOrDefaultAsync<DuesRow>(
            $"""
            SELECT l.id AS "Id", l.status AS "Status", l.member_id AS "MemberId", m.name_en AS "MemberName", s.account_no AS "AccountNo",
                   l.principal AS "Principal", l.outstanding AS "Outstanding", l.rate AS "Rate", l.penal_rate AS "PenalRate",
                   l.min_interest_days::int AS "MinInterestDays", l.sanctioned_on AS "SanctionedOn", l.due_date AS "DueDate",
                   l.accrued_till AS "AccruedTill", l.interest_carry AS "InterestCarry", l.penal_carry AS "PenalCarry", l.interest_paid AS "InterestPaid"
              FROM gold_loan l JOIN member m ON m.id = l.member_id LEFT JOIN sub_account s ON s.id = l.sub_account_id
             WHERE l.id = @id AND l.branch_id = @branchId {(forUpdate ? "FOR UPDATE OF l" : "")}
            """, new { id, branchId }, tx) ?? throw DomainException.NotFound("Gold loan");

    private static GoldDues DuesOf(DuesRow l, DateOnly day, bool closing) =>
        GoldMath.Dues(l.Outstanding, l.Rate, l.PenalRate, l.SanctionedOn!.Value, l.DueDate!.Value, l.AccruedTill!.Value, l.InterestCarry,
            l.PenalCarry, l.InterestPaid, l.MinInterestDays, day, closing);

    // ------------------------------------------------------------------ reading

    public static async Task<GoldLoanView> GetAsync(NpgsqlConnection conn, RequestContext ctx, long id)
    {
        ctx.Require("member.view");
        var day = await DayAsync(conn, null, ctx.BranchId);
        var v = await conn.QuerySingleOrDefaultAsync<ViewRow>(
            """
            SELECT l.id AS "Id", s.account_no AS "AccountNo", l.status AS "Status", l.member_id AS "MemberId", m.member_no AS "MemberNo",
                   m.name_en AS "MemberName", m.name_kn AS "MemberNameKn", l.scheme_code AS "SchemeCode", sc.name_en AS "SchemeNameEn",
                   sc.name_kn AS "SchemeNameKn", l.applied_on AS "AppliedOn", l.sanctioned_on AS "SanctionedOn", l.due_date AS "DueDate",
                   l.months::int AS "Months",
                   l.principal AS "Principal", l.outstanding AS "Outstanding", l.rate AS "Rate", l.penal_rate AS "PenalRate",
                   l.min_interest_days::int AS "MinInterestDays", l.gold_rate AS "GoldRate", l.gross_weight AS "GrossWeight",
                   l.net_weight AS "NetWeight", l.fine_weight AS "FineWeight", l.gold_value AS "GoldValue", l.eligible AS "Eligible",
                   l.processing_fee AS "ProcessingFee", l.appraisal_fee AS "AppraisalFee", l.disburse_to AS "DisburseTo",
                   ds.account_no AS "DisburseAccountNo", l.packet_no AS "PacketNo", l.appraiser AS "Appraiser", l.remarks AS "Remarks",
                   l.interest_paid AS "InterestPaid", l.penal_paid AS "PenalPaid", l.closed_on AS "ClosedOn", l.released_to AS "ReleasedTo",
                   l.released_at AS "ReleasedAt", l.request_id AS "RequestId", l.open_voucher_id AS "OpenVoucherId", ov.voucher_no AS "OpenVoucherNo",
                   l.close_voucher_id AS "CloseVoucherId", cv.voucher_no AS "CloseVoucherNo",
                   coalesce(cu.full_name, cu.username) AS "CreatedBy", coalesce(su.full_name, su.username) AS "SanctionedBy",
                   b.code AS "BranchCode"
              FROM gold_loan l
              JOIN member m ON m.id = l.member_id
              JOIN gold_loan_scheme sc ON sc.code = l.scheme_code
              JOIN branch b ON b.id = l.branch_id
              JOIN app_user cu ON cu.id = l.created_by
              LEFT JOIN app_user su ON su.id = l.sanctioned_by
              LEFT JOIN sub_account s ON s.id = l.sub_account_id
              LEFT JOIN sub_account ds ON ds.id = l.disburse_account_id
              LEFT JOIN voucher ov ON ov.id = l.open_voucher_id
              LEFT JOIN voucher cv ON cv.id = l.close_voucher_id
             WHERE l.id = @id AND l.branch_id = @b
            """, new { id, b = ctx.BranchId, day }) ?? throw DomainException.NotFound("Gold loan");

        var items = (await conn.QueryAsync<GoldItem>(
            """
            SELECT seq::int AS "Seq", kind AS "Kind", description AS "Description", pieces::int AS "Pieces", gross_weight AS "GrossWeight",
                   deduction AS "Deduction", net_weight AS "NetWeight", carat AS "Carat", fine_weight AS "FineWeight",
                   round(fine_weight * @rate, 2) AS "Value"
              FROM gold_loan_item WHERE loan_id = @id ORDER BY seq
            """, new { id, rate = v.GoldRate })).ToList();
        var today = await RateOnAsync(conn, null, day);
        GoldDues? dues = null, closingDues = null;
        decimal? todayValue = today is { } t ? GoldMath.Round(v.FineWeight * t.Rate) : null;
        decimal? ltv = null;
        if (v.Status == "ACTIVE")
        {
            var row = await LoadForDuesAsync(conn, null, id, ctx.BranchId, forUpdate: false);
            dues = DuesOf(row, day, closing: false);
            closingDues = DuesOf(row, day, closing: true);
            if (todayValue is > 0) ltv = Math.Round((dues.Principal + dues.Interest + dues.Penal) / todayValue.Value * 100m, 2);
        }
        var txns = v.AccountNo is null ? [] : await TransactionsAsync(conn, v.AccountNo);
        return new GoldLoanView(v.Id, v.AccountNo, v.Status, v.MemberId, v.MemberNo, v.MemberName, v.MemberNameKn, v.SchemeCode, v.SchemeNameEn,
            v.SchemeNameKn, v.AppliedOn, v.SanctionedOn, v.DueDate, v.Months, v.Principal, v.Outstanding, v.Rate, v.PenalRate, v.MinInterestDays,
            v.GoldRate, v.GrossWeight, v.NetWeight, v.FineWeight, v.GoldValue, v.Eligible, v.ProcessingFee, v.AppraisalFee, v.DisburseTo,
            v.DisburseAccountNo, v.PacketNo, v.Appraiser, v.Remarks, v.InterestPaid, v.PenalPaid, v.ClosedOn, v.ReleasedTo, v.ReleasedAt,
            v.RequestId, v.OpenVoucherId, v.OpenVoucherNo, v.CloseVoucherId, v.CloseVoucherNo, v.CreatedBy, v.SanctionedBy, v.BranchCode, day,
            today?.Rate, todayValue, ltv, dues, closingDues, items, txns, await PhotosOfAsync(conn, id));
    }

    private sealed record ViewRow(long Id, string? AccountNo, string Status, long MemberId, string MemberNo, string MemberName, string? MemberNameKn,
        string SchemeCode, string SchemeNameEn, string SchemeNameKn, DateOnly AppliedOn, DateOnly? SanctionedOn, DateOnly? DueDate, int Months,
        decimal Principal, decimal Outstanding, decimal Rate, decimal PenalRate, int MinInterestDays, decimal GoldRate, decimal GrossWeight,
        decimal NetWeight, decimal FineWeight, decimal GoldValue, decimal Eligible, decimal ProcessingFee, decimal AppraisalFee, string DisburseTo,
        string? DisburseAccountNo, string? PacketNo, string? Appraiser, string? Remarks, decimal InterestPaid, decimal PenalPaid, DateOnly? ClosedOn,
        string? ReleasedTo, DateTime? ReleasedAt, long? RequestId, long? OpenVoucherId, string? OpenVoucherNo, long? CloseVoucherId,
        string? CloseVoucherNo, string CreatedBy, string? SanctionedBy, string BranchCode);

    private sealed record TxnRow(long VoucherId, string VoucherNo, DateTime PostedAt, DateOnly BusinessDate, string EventCode, bool IsReversal,
        bool Reversed, decimal Loan, decimal Interest, decimal Penal, decimal Fees, string? OtherAccountNo, string? OtherGl, string? Narration, string By);

    private static async Task<List<GoldTxn>> TransactionsAsync(NpgsqlConnection conn, string accountNo)
    {
        var rows = await conn.QueryAsync<TxnRow>(
            """
            WITH acct AS (SELECT id FROM sub_account WHERE account_no = @accountNo)
            SELECT v.id AS "VoucherId", v.voucher_no AS "VoucherNo", v.posted_at AS "PostedAt", v.business_date AS "BusinessDate",
                   v.event_code AS "EventCode", v.reverses_voucher_id IS NOT NULL AS "IsReversal",
                   EXISTS (SELECT 1 FROM voucher r WHERE r.reverses_voucher_id = v.id) AS "Reversed",
                   coalesce((SELECT sum(l.debit - l.credit) FROM voucher_line l, acct WHERE l.voucher_id = v.id AND l.sub_account_id = acct.id), 0) AS "Loan",
                   coalesce((SELECT sum(l.credit - l.debit) FROM voucher_line l WHERE l.voucher_id = v.id AND l.gl_code = @interestGl), 0) AS "Interest",
                   coalesce((SELECT sum(l.credit - l.debit) FROM voucher_line l WHERE l.voucher_id = v.id AND l.gl_code = @penalGl), 0) AS "Penal",
                   coalesce((SELECT sum(l.credit - l.debit) FROM voucher_line l WHERE l.voucher_id = v.id AND l.gl_code IN (@processingGl, @appraisalGl)), 0) AS "Fees",
                   o.account_no AS "OtherAccountNo", o.control_gl_code AS "OtherGl", v.narration AS "Narration",
                   coalesce(u.full_name, u.username) AS "By"
              FROM voucher v
              JOIN app_user u ON u.id = v.maker_id
              LEFT JOIN LATERAL (
                  SELECT os.account_no, os.control_gl_code FROM voucher_line l JOIN sub_account os ON os.id = l.sub_account_id, acct
                   WHERE l.voucher_id = v.id AND l.sub_account_id <> acct.id ORDER BY l.line_no LIMIT 1) o ON true
             WHERE v.id IN (SELECT l.voucher_id FROM voucher_line l, acct WHERE l.sub_account_id = acct.id)
                OR v.id IN (SELECT g.open_voucher_id FROM gold_loan g JOIN acct ON acct.id = g.sub_account_id)
                OR v.id IN (SELECT g.close_voucher_id FROM gold_loan g JOIN acct ON acct.id = g.sub_account_id)
             ORDER BY v.posted_at, v.id
            """, new { accountNo, interestGl = InterestGl, penalGl = PenalGl, processingGl = ProcessingGl, appraisalGl = AppraisalGl });
        return rows.Select(r => new GoldTxn(r.VoucherId, r.VoucherNo, new DateTimeOffset(DateTime.SpecifyKind(r.PostedAt, DateTimeKind.Utc)), r.BusinessDate,
            r.IsReversal ? "REVERSAL" : r.EventCode switch { "GL_DISBURSE" => "DISBURSE", "GL_REPAY" => "PAYMENT", "GL_CLOSE" => "CLOSURE", _ => r.EventCode },
            r.Loan, r.Interest, r.Penal, r.Fees,
            r.OtherGl is null ? null : r.OtherGl == CashGl ? "CASH" : "SB", r.OtherGl == CashGl ? null : r.OtherAccountNo,
            r.Narration, r.By, r.Reversed)).ToList();
    }

    public static readonly string[] Views = ["ACTIVE", "PENDING", "OVERDUE", "SOON", "CLOSED", "ALL"];

    // ---- Packet numbers and photos of the ornaments ----

    private const int MaxPhotos = 8;
    private const int MaxPhotoBytes = 1_048_576;
    private sealed record ParsedPhoto(string ContentType, byte[] Content, string? Caption);

    public static async Task<NextPacket> NextPacketAsync(NpgsqlConnection conn, RequestContext ctx)
    {
        ctx.Require("txn.post");
        return new NextPacket(await NextPacketNoAsync(conn, null, ctx.BranchId));
    }

    /// <summary>The number after the highest P-nnnn packet used at the branch.</summary>
    private static async Task<string> NextPacketNoAsync(NpgsqlConnection conn, NpgsqlTransaction? tx, short branchId)
    {
        var max = await conn.ExecuteScalarAsync<int?>(
            @"SELECT max(substring(packet_no FROM '^P-(\d{1,8})$')::int) FROM gold_loan WHERE branch_id = @b", new { b = branchId }, tx) ?? 0;
        return $"P-{max + 1:0000}";
    }

    private static List<ParsedPhoto> ParsePhotos(IReadOnlyList<GoldPhotoInput>? input, bool required, bool release = false)
    {
        var list = input ?? [];
        if (required && list.Count == 0)
            throw new DomainException("PHOTO_REQUIRED", release ? "Take at least one photo of the ornaments being handed back" : "Take at least one photo of the ornaments");
        if (list.Count > MaxPhotos) throw new DomainException("VALIDATION", $"at most {MaxPhotos} photos for one loan");
        var parsed = new List<ParsedPhoto>();
        foreach (var p in list)
        {
            byte[] bytes;
            try { bytes = Convert.FromBase64String(p.Base64 ?? ""); }
            catch (FormatException) { throw new DomainException("VALIDATION", "a photo could not be read"); }
            if (bytes.Length == 0 || bytes.Length > MaxPhotoBytes) throw new DomainException("VALIDATION", "each photo must be under 1 MB");
            if (!Sangha.Core.Members.MemberService.LooksLike(bytes, p.ContentType)) throw new DomainException("VALIDATION", "photos must be JPG, PNG or WEBP images");
            var caption = string.IsNullOrWhiteSpace(p.Caption) ? null : p.Caption.Trim();
            if (caption is { Length: > 80 }) caption = caption[..80];
            parsed.Add(new ParsedPhoto(p.ContentType, bytes, caption));
        }
        return parsed;
    }

    private static Task InsertPhotoAsync(NpgsqlConnection conn, NpgsqlTransaction tx, long loanId, int seq, ParsedPhoto p, long by, string stage = "PLEDGE") =>
        conn.ExecuteAsync(
            """
            INSERT INTO gold_loan_photo (loan_id, seq, stage, caption, content_type, content, taken_by)
            VALUES (@loanId, @seq, @stage, @caption, @type, @content, @by)
            """, new { loanId, seq = (short)seq, stage, caption = p.Caption, type = p.ContentType, content = p.Content, by }, tx);

    private static async Task<IReadOnlyList<GoldPhoto>> PhotosOfAsync(NpgsqlConnection conn, long loanId) =>
        (await conn.QueryAsync<GoldPhoto>(
            """
            SELECT p.seq::int AS "Seq", p.stage AS "Stage", p.caption AS "Caption", u.full_name AS "TakenBy", p.taken_at AS "TakenAt"
              FROM gold_loan_photo p JOIN app_user u ON u.id = p.taken_by
             WHERE p.loan_id = @loanId ORDER BY p.seq
            """, new { loanId })).ToList();

    /// <summary>Adds a photo while the gold is with the sangha (waiting for sanction or running).</summary>
    public static async Task<IReadOnlyList<GoldPhoto>> AddPhotoAsync(NpgsqlConnection conn, RequestContext ctx, long id, GoldPhotoInput input)
    {
        ctx.Require("txn.post");
        var photo = ParsePhotos([input], required: true)[0];
        await conn.InTransactionAsync(async tx =>
        {
            var loan = await conn.QuerySingleOrDefaultAsync<(long Id, string Status, long MemberId)?>(
                "SELECT id, status, member_id FROM gold_loan WHERE id = @id AND branch_id = @b FOR UPDATE", new { id, b = ctx.BranchId }, tx)
                ?? throw DomainException.NotFound("Gold loan");
            if (loan.Status is not ("PENDING" or "ACTIVE")) throw DomainException.Conflict("LOAN_NOT_OPEN", "Photos can be added only while the gold is held");
            var count = await conn.ExecuteScalarAsync<int>("SELECT count(*) FROM gold_loan_photo WHERE loan_id = @id", new { id }, tx);
            if (count >= MaxPhotos) throw new DomainException("VALIDATION", $"at most {MaxPhotos} photos for one loan");
            var seq = await conn.ExecuteScalarAsync<int>("SELECT coalesce(max(seq), 0) + 1 FROM gold_loan_photo WHERE loan_id = @id", new { id }, tx);
            await InsertPhotoAsync(conn, tx, id, seq, photo, ctx.UserId);
            await Audit.WriteAsync(conn, tx, ctx, "GOLD_PHOTO_ADDED", "member", loan.MemberId.ToString(), new { loanId = id, seq });
            return 0;
        });
        return await PhotosOfAsync(conn, id);
    }

    public static async Task<(byte[] Content, string ContentType)> PhotoAsync(NpgsqlConnection conn, RequestContext ctx, long id, int seq)
    {
        ctx.Require("member.view");
        var p = await conn.QuerySingleOrDefaultAsync<(byte[] Content, string ContentType)>(
            """
            SELECT p.content, p.content_type FROM gold_loan_photo p JOIN gold_loan l ON l.id = p.loan_id
             WHERE p.loan_id = @id AND p.seq = @seq AND l.branch_id = @b
            """, new { id, seq = (short)seq, b = ctx.BranchId });
        return p.Content is null ? throw DomainException.NotFound("Photo") : p;
    }

    public static async Task<GoldListResult> ListAsync(NpgsqlConnection conn, RequestContext ctx, GoldListQuery query)
    {
        ctx.Require("member.view");
        var day = await DayAsync(conn, null, ctx.BranchId);
        var days = Math.Clamp(query.Days ?? 30, 1, 365);
        var soon = day.AddDays(days);
        var view = (query.View ?? "ACTIVE").ToUpperInvariant();
        var filter = view switch
        {
            "PENDING" => "l.status = 'PENDING'",
            "OVERDUE" => "l.status = 'ACTIVE' AND l.due_date < @day",
            "SOON" => "l.status = 'ACTIVE' AND l.due_date >= @day AND l.due_date <= @soon",
            "CLOSED" => "l.status = 'CLOSED'",
            "ALL" => "l.status <> 'REJECTED'",
            _ => "l.status = 'ACTIVE'",
        };
        var dateCol = view == "CLOSED" ? "l.closed_on" : view == "PENDING" ? "l.applied_on" : "l.sanctioned_on";
        var order = view switch
        {
            "OVERDUE" or "SOON" => "l.due_date, l.id",
            "CLOSED" => "l.closed_on DESC, l.id DESC",
            _ => "l.id DESC",
        };
        var term = (query.Q ?? "").Trim();
        var items = (await conn.QueryAsync<GoldListItem>(
            $"""
            SELECT l.id AS "Id", s.account_no AS "AccountNo", l.member_id AS "MemberId", m.member_no AS "MemberNo", m.name_en AS "MemberName",
                   m.name_kn AS "MemberNameKn", l.scheme_code AS "SchemeCode", sc.name_en AS "SchemeNameEn", sc.name_kn AS "SchemeNameKn",
                   l.status AS "Status", l.applied_on AS "AppliedOn", l.sanctioned_on AS "SanctionedOn", l.due_date AS "DueDate",
                   l.principal AS "Principal", l.outstanding AS "Outstanding", l.rate AS "Rate", l.net_weight AS "NetWeight",
                   l.fine_weight AS "FineWeight", l.packet_no AS "PacketNo", l.closed_on AS "ClosedOn", l.interest_paid AS "InterestPaid",
                   coalesce(u.full_name, u.username) AS "CreatedBy", l.released_to AS "ReleasedTo"
              FROM gold_loan l JOIN member m ON m.id = l.member_id JOIN gold_loan_scheme sc ON sc.code = l.scheme_code
              JOIN app_user u ON u.id = l.created_by LEFT JOIN sub_account s ON s.id = l.sub_account_id
             WHERE l.branch_id = @b AND {filter}
               AND (@memberId::bigint IS NULL OR l.member_id = @memberId::bigint)
               AND (@from::date IS NULL OR {dateCol} >= @from::date)
               AND (@to::date IS NULL OR {dateCol} <= @to::date)
               AND (@scheme::text IS NULL OR l.scheme_code = @scheme::text)
               AND (@term = '' OR s.account_no ILIKE @like OR m.member_no ILIKE @like OR m.name_en ILIKE @like
                    OR coalesce(m.name_kn, '') ILIKE @like OR m.phone = @term OR l.packet_no ILIKE @like)
             ORDER BY {order}
             LIMIT 5000
            """, new
            {
                b = ctx.BranchId, day, soon, memberId = query.MemberId, from = query.From, to = query.To,
                scheme = string.IsNullOrWhiteSpace(query.Scheme) ? null : query.Scheme.Trim().ToUpperInvariant(), term, like = $"%{term}%",
            })).ToList();
        var c = await conn.QuerySingleAsync<(int Active, int Pending, int Overdue, int Soon, int Closed, decimal Outstanding, decimal Weight)>(
            """
            SELECT count(*) FILTER (WHERE status = 'ACTIVE')::int, count(*) FILTER (WHERE status = 'PENDING')::int,
                   count(*) FILTER (WHERE status = 'ACTIVE' AND due_date < @day)::int,
                   count(*) FILTER (WHERE status = 'ACTIVE' AND due_date >= @day AND due_date <= @soon)::int,
                   count(*) FILTER (WHERE status = 'CLOSED')::int,
                   coalesce(sum(outstanding) FILTER (WHERE status = 'ACTIVE'), 0),
                   coalesce(sum(net_weight) FILTER (WHERE status IN ('ACTIVE', 'PENDING')), 0)
              FROM gold_loan WHERE branch_id = @b
            """, new { b = ctx.BranchId, day, soon });
        var rate = await RateOnAsync(conn, null, day);
        return new GoldListResult(items, items.Count, items.Sum(i => i.Principal), items.Sum(i => i.Outstanding), items.Sum(i => i.NetWeight), day, days,
            c.Active, c.Pending, c.Overdue, c.Soon, c.Closed, c.Outstanding, c.Weight, rate?.Rate, rate?.On);
    }

    // ------------------------------------------------------------------ helpers

    private static async Task EnsureDrawerHoldsAsync(NpgsqlConnection conn, NpgsqlTransaction tx, string drawer, decimal amount)
    {
        var balance = await conn.ExecuteScalarAsync<decimal>(
            "SELECT coalesce((SELECT ab.balance FROM account_balance ab JOIN sub_account s ON s.id = ab.sub_account_id WHERE s.account_no = @drawer), 0)",
            new { drawer }, tx);
        if (balance < amount)
            throw new DomainException("DRAWER_SHORT", $"Cash drawer {drawer} has only ₹{balance:0.00}; ₹{amount:0.00} is needed to pay this loan");
    }

    /// <summary>The gold loan product; created on first use for a sangha set up before gold loans existed.</summary>
    private static async Task<(short Id, string Prefix)> ProductAsync(NpgsqlConnection conn, NpgsqlTransaction tx)
    {
        await conn.ExecuteAsync(
            """
            INSERT INTO product (code, kind, name_en, name_kn, control_gl_code, account_prefix, rules)
            SELECT 'GL', 'LOAN', 'Gold loan', 'ಬಂಗಾರ ಆಭರಣ ಸಾಲ', '3401', 'GL', '{}'
             WHERE NOT EXISTS (SELECT 1 FROM product WHERE code = 'GL')
            ON CONFLICT (code) DO NOTHING
            """, transaction: tx);
        return await conn.QuerySingleAsync<(short Id, string Prefix)>(
            "SELECT id, account_prefix FROM product WHERE code = 'GL'", transaction: tx);
    }

    private static async Task<DateOnly> DayAsync(NpgsqlConnection conn, NpgsqlTransaction? tx, short branchId) =>
        await conn.QuerySingleOrDefaultAsync<DateOnly?>(
            "SELECT business_date FROM business_day WHERE branch_id = @b ORDER BY (state = 'OPEN') DESC, business_date DESC LIMIT 1",
            new { b = branchId }, tx) ?? DateOnly.FromDateTime(DateTime.Today);
}

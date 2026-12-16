using System.Globalization;
using System.Text.Json;
using Dapper;
using Npgsql;
using Sangha.Core.Common;
using Sangha.Core.Data;
using Sangha.Core.Ledger;

namespace Sangha.Core.Deposits;

public sealed record SavingsInterestSettings(string Frequency, int FromDay, bool RoundRupee, decimal Rate, decimal SeniorExtra, DateOnly? RateFrom,
    IReadOnlyList<SavingsRate> RateHistory);
public sealed record SavingsRate(DateOnly EffectiveFrom, decimal Rate, decimal SeniorExtra, string? ApprovedBy);
public sealed record SavingsInterestSettingsInput(string Frequency, int FromDay, bool RoundRupee, decimal Rate, decimal SeniorExtra);

public sealed record InterestMonth(DateOnly Month, decimal MinBalance, decimal Rate, decimal Interest);
public sealed record InterestLine(string AccountNo, long MemberId, string MemberNo, string MemberName, string? MemberNameKn, bool Senior,
    decimal Balance, IReadOnlyList<InterestMonth> Months, decimal Interest);
public sealed record InterestPreview(DateOnly? PeriodFrom, DateOnly? PeriodTo, string Frequency, int FromDay, bool RoundRupee,
    IReadOnlyList<InterestLine> Lines, int Accounts, int WithoutInterest, decimal Total, DateOnly? BusinessDate, IReadOnlyList<DateOnly> DueEnds,
    DateOnly? NextEnd, string? Problem);
public sealed record InterestRun(long Id, DateOnly PeriodFrom, DateOnly PeriodTo, string Frequency, int FromDay, int Accounts, decimal Total,
    string Status, long? VoucherId, string? VoucherNo, string RunBy, DateTime RunAt, DateOnly BusinessDate, string? ReversedBy,
    DateTime? ReversedAt, string? ReverseReason, long? ReverseVoucherId, string? ReverseVoucherNo);
public sealed record InterestRunDetail(InterestRun Run, IReadOnlyList<InterestLine> Lines, bool CanReverse);
public sealed record InterestPostInput(DateOnly PeriodTo, string IdempotencyKey);
public sealed record InterestReverseInput(string Reason);

/// <summary>
/// Savings interest on the lowest balance between the set day (the 10th) and the month's end, credited at the end of each
/// period. A run always starts the day after the last one, so no month is paid twice or missed.
/// </summary>
public static class SavingsInterestService
{
    private const string ExpenseGl = "5101";
    public static readonly string[] Frequencies = ["MONTHLY", "QUARTERLY", "HALF_YEARLY", "YEARLY"];

    /// <summary>Whether a period ends with this month: quarters and halves follow the financial year (April to March).</summary>
    public static bool EndsPeriod(string frequency, int month) => frequency switch
    {
        "MONTHLY" => true,
        "QUARTERLY" => month is 3 or 6 or 9 or 12,
        "HALF_YEARLY" => month is 3 or 9,
        "YEARLY" => month == 3,
        _ => false,
    };

    /// <summary>One month's interest: lowest balance × yearly rate ÷ 12, never on a balance below zero.</summary>
    public static decimal MonthInterest(decimal minBalance, decimal rate) =>
        minBalance <= 0 ? 0 : minBalance * rate / 100m / 12m;

    public static decimal RoundTotal(decimal raw, bool rupee) =>
        Math.Round(raw, rupee ? 0 : 2, MidpointRounding.AwayFromZero);

    private static DateOnly MonthEnd(DateOnly d) => new DateOnly(d.Year, d.Month, 1).AddMonths(1).AddDays(-1);

    private sealed record Product(short Id, string Rules);
    private sealed record Rules(string Frequency, int FromDay, bool RoundRupee);

    private static Rules ParseRules(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var r = doc.RootElement;
        var freq = r.TryGetProperty("interest_frequency", out var f) && f.ValueKind == JsonValueKind.String ? f.GetString()! : "HALF_YEARLY";
        var day = r.TryGetProperty("interest_from_day", out var d) && d.ValueKind == JsonValueKind.Number ? d.GetInt32() : 10;
        var round = !r.TryGetProperty("interest_round_rupee", out var x) || x.ValueKind != JsonValueKind.False;
        return new Rules(Frequencies.Contains(freq) ? freq : "HALF_YEARLY", Math.Clamp(day, 1, 28), round);
    }

    private static async Task<Product> SavingsProductAsync(NpgsqlConnection conn, NpgsqlTransaction? tx, bool forUpdate = false) =>
        await conn.QuerySingleOrDefaultAsync<Product>(
            "SELECT id AS \"Id\", rules::text AS \"Rules\" FROM product WHERE kind = 'SAVINGS' AND is_active ORDER BY id LIMIT 1" + (forUpdate ? " FOR UPDATE" : ""),
            transaction: tx) ?? throw DomainException.NotFound("Savings product");

    private static async Task<List<SavingsRate>> RatesAsync(NpgsqlConnection conn, NpgsqlTransaction? tx, short productId) =>
        (await conn.QueryAsync<SavingsRate>(
            """
            SELECT r.effective_from AS "EffectiveFrom", r.rate AS "Rate", r.senior_extra AS "SeniorExtra", coalesce(u.full_name, u.username) AS "ApprovedBy"
              FROM product_rate r LEFT JOIN app_user u ON u.id = r.approved_by
             WHERE r.product_id = @p ORDER BY r.effective_from DESC
            """, new { p = productId }, tx)).ToList();

    private static async Task<DateOnly?> BusinessDateAsync(NpgsqlConnection conn, NpgsqlTransaction? tx, short branchId) =>
        await conn.QuerySingleOrDefaultAsync<DateOnly?>(
            "SELECT business_date FROM business_day WHERE branch_id = @b ORDER BY (state = 'OPEN') DESC, business_date DESC LIMIT 1",
            new { b = branchId }, tx);

    // ---------------- Settings ----------------

    public static async Task<SavingsInterestSettings> SettingsAsync(NpgsqlConnection conn, RequestContext ctx)
    {
        ctx.Require("account.view");
        var p = await SavingsProductAsync(conn, null);
        var rules = ParseRules(p.Rules);
        var rates = await RatesAsync(conn, null, p.Id);
        var now = rates.FirstOrDefault();
        return new SavingsInterestSettings(rules.Frequency, rules.FromDay, rules.RoundRupee, now?.Rate ?? 0, now?.SeniorExtra ?? 0, now?.EffectiveFrom, rates);
    }

    /// <summary>Changes how interest is worked out. A new rate applies from the business date onwards; months before keep their rate.</summary>
    public static async Task<SavingsInterestSettings> SaveSettingsAsync(NpgsqlConnection conn, RequestContext ctx, SavingsInterestSettingsInput req)
    {
        ctx.Require("settings.edit");
        if (!Frequencies.Contains(req.Frequency)) throw new DomainException("VALIDATION", "frequency must be MONTHLY, QUARTERLY, HALF_YEARLY or YEARLY");
        if (req.FromDay is < 1 or > 28) throw new DomainException("VALIDATION", "the lowest balance is taken from a day between 1 and 28");
        if (req.Rate is < 0 or >= 20 || req.SeniorExtra is < 0 or > 5) throw new DomainException("VALIDATION", "rate must be under 20% and the senior extra at most 5%");
        await conn.InTransactionAsync(async tx =>
        {
            var p = await SavingsProductAsync(conn, tx, forUpdate: true);
            var before = ParseRules(p.Rules);
            await conn.ExecuteAsync(
                "UPDATE product SET rules = rules || @r::jsonb WHERE id = @id",
                new { id = p.Id, r = JsonSerializer.Serialize(new { interest_frequency = req.Frequency, interest_from_day = req.FromDay, interest_round_rupee = req.RoundRupee }) }, tx);
            var rates = await RatesAsync(conn, tx, p.Id);
            var current = rates.FirstOrDefault();
            if (current is null || current.Rate != req.Rate || current.SeniorExtra != req.SeniorExtra)
            {
                var from = await BusinessDateAsync(conn, tx, ctx.BranchId) ?? DateOnly.FromDateTime(DateTime.Today);
                await conn.ExecuteAsync(
                    """
                    INSERT INTO product_rate (product_id, effective_from, rate, senior_extra, approved_by) VALUES (@p, @from, @rate, @extra, @u)
                    ON CONFLICT (product_id, effective_from) DO UPDATE SET rate = excluded.rate, senior_extra = excluded.senior_extra, approved_by = excluded.approved_by
                    """, new { p = p.Id, from, rate = req.Rate, extra = req.SeniorExtra, u = ctx.UserId }, tx);
            }
            await Audit.WriteAsync(conn, tx, ctx, "SETTING_CHANGED", "product", "SB", new
            {
                section = "SB_INTEREST", before = new { before.Frequency, before.FromDay, before.RoundRupee, current?.Rate, current?.SeniorExtra },
                after = req,
            });
            return 0;
        });
        return await SettingsAsync(conn, ctx);
    }

    // ---------------- Working it out ----------------

    /// <summary>The day after the last posted run, or the first of the month the oldest savings account opened.</summary>
    private static async Task<DateOnly?> PeriodFromAsync(NpgsqlConnection conn, NpgsqlTransaction? tx, short branchId, short productId)
    {
        var last = await conn.QuerySingleOrDefaultAsync<DateOnly?>(
            "SELECT max(period_to) FROM sb_interest_run WHERE branch_id = @b AND product_id = @p AND status = 'POSTED'", new { b = branchId, p = productId }, tx);
        if (last is { } l) return l.AddDays(1);
        var first = await conn.QuerySingleOrDefaultAsync<DateOnly?>(
            "SELECT min(opened_on) FROM sub_account WHERE branch_id = @b AND product_id = @p", new { b = branchId, p = productId }, tx);
        return first is { } f ? new DateOnly(f.Year, f.Month, 1) : null;
    }

    /// <summary>Period ends from the start up to the business date, oldest first.</summary>
    private static List<DateOnly> DueEnds(DateOnly from, DateOnly businessDate, string frequency)
    {
        var ends = new List<DateOnly>();
        for (var m = MonthEnd(from); m <= businessDate; m = MonthEnd(m.AddDays(1)))
            if (EndsPeriod(frequency, m.Month)) ends.Add(m);
        return ends;
    }

    private sealed record MonthRow(long SubAccountId, string AccountNo, long MemberId, string MemberNo, string MemberName, string? MemberNameKn,
        DateOnly? DateOfBirth, decimal Balance, DateOnly Month, decimal MinBalance);

    private static async Task<List<InterestLine>> ComputeAsync(NpgsqlConnection conn, NpgsqlTransaction? tx, short branchId, short productId,
        DateOnly from, DateOnly to, Rules rules, List<SavingsRate> rates)
    {
        // End-of-day balance for every account and day of the period, then the lowest from the set day to the month's end
        var rows = (await conn.QueryAsync<MonthRow>(
            """
            WITH accts AS (
                SELECT s.id, s.account_no, s.member_id, m.member_no, m.name_en, m.name_kn, m.date_of_birth, coalesce(ab.balance, 0) AS balance
                  FROM sub_account s JOIN member m ON m.id = s.member_id LEFT JOIN account_balance ab ON ab.sub_account_id = s.id
                 WHERE s.product_id = @p AND s.branch_id = @b AND s.status <> 'CLOSED' AND s.opened_on <= @to),
            days AS (SELECT d::date AS d FROM generate_series(@from::date, @to::date, interval '1 day') AS d),
            opening AS (
                SELECT vl.sub_account_id AS id, sum(vl.credit - vl.debit) AS bal
                  FROM voucher_line vl JOIN voucher v ON v.id = vl.voucher_id
                 WHERE vl.sub_account_id IN (SELECT id FROM accts) AND v.business_date < @from
                 GROUP BY vl.sub_account_id),
            moves AS (
                SELECT vl.sub_account_id AS id, v.business_date AS d, sum(vl.credit - vl.debit) AS delta
                  FROM voucher_line vl JOIN voucher v ON v.id = vl.voucher_id
                 WHERE vl.sub_account_id IN (SELECT id FROM accts) AND v.business_date BETWEEN @from AND @to
                 GROUP BY vl.sub_account_id, v.business_date),
            eod AS (
                SELECT a.id, d.d, coalesce(o.bal, 0) + sum(coalesce(mv.delta, 0)) OVER (PARTITION BY a.id ORDER BY d.d) AS bal
                  FROM accts a CROSS JOIN days d
                  LEFT JOIN opening o ON o.id = a.id
                  LEFT JOIN moves mv ON mv.id = a.id AND mv.d = d.d)
            SELECT a.id AS "SubAccountId", a.account_no AS "AccountNo", a.member_id AS "MemberId", a.member_no AS "MemberNo",
                   a.name_en AS "MemberName", a.name_kn AS "MemberNameKn", a.date_of_birth AS "DateOfBirth", a.balance AS "Balance",
                   date_trunc('month', e.d)::date AS "Month", min(e.bal) AS "MinBalance"
              FROM eod e JOIN accts a ON a.id = e.id
             WHERE extract(day FROM e.d) >= @fromDay
             GROUP BY a.id, a.account_no, a.member_id, a.member_no, a.name_en, a.name_kn, a.date_of_birth, a.balance, date_trunc('month', e.d)
             ORDER BY a.account_no, 9
            """, new { p = productId, b = branchId, from, to, fromDay = rules.FromDay }, tx)).ToList();

        var lines = new List<InterestLine>();
        foreach (var acct in rows.GroupBy(r => r.SubAccountId))
        {
            var first = acct.First();
            var months = new List<InterestMonth>();
            decimal raw = 0;
            var senior = false;
            foreach (var m in acct)
            {
                var end = MonthEnd(m.Month);
                var rate = rates.FirstOrDefault(r => r.EffectiveFrom <= end);
                var isSenior = first.DateOfBirth is { } dob && dob.AddYears(60) <= end;
                senior |= isSenior;
                var yearly = (rate?.Rate ?? 0) + (isSenior ? rate?.SeniorExtra ?? 0 : 0);
                var interest = MonthInterest(m.MinBalance, yearly);
                raw += interest;
                months.Add(new InterestMonth(m.Month, m.MinBalance, yearly, Math.Round(interest, 2, MidpointRounding.AwayFromZero)));
            }
            lines.Add(new InterestLine(first.AccountNo, first.MemberId, first.MemberNo, first.MemberName, first.MemberNameKn, senior,
                first.Balance, months, RoundTotal(raw, rules.RoundRupee)));
        }
        return lines;
    }

    public static async Task<InterestPreview> PreviewAsync(NpgsqlConnection conn, RequestContext ctx, DateOnly? periodTo)
    {
        ctx.Require("txn.approve");
        var p = await SavingsProductAsync(conn, null);
        var rules = ParseRules(p.Rules);
        var day = await BusinessDateAsync(conn, null, ctx.BranchId);
        var from = await PeriodFromAsync(conn, null, ctx.BranchId, p.Id);
        if (day is null || from is null)
            return new InterestPreview(from, null, rules.Frequency, rules.FromDay, rules.RoundRupee, [], 0, 0, 0, day, [], null, "There are no savings accounts yet");
        var ends = DueEnds(from.Value, day.Value, rules.Frequency);
        var next = MonthEnd(from.Value);
        while (!EndsPeriod(rules.Frequency, next.Month)) next = MonthEnd(next.AddDays(1));
        var to = periodTo ?? (ends.Count > 0 ? ends[0] : next);
        string? problem = null;
        if (!ends.Contains(to)) problem = to > day ? $"The period ends on {to:dd-MM-yyyy}; interest can be credited from that day" : "Pick one of the period ends listed";
        var rates = await RatesAsync(conn, null, p.Id);
        if (rates.Count == 0) problem ??= "Set the savings interest rate first";
        var lines = await ComputeAsync(conn, null, ctx.BranchId, p.Id, from.Value, to, rules, rates);
        var paid = lines.Where(l => l.Interest > 0).ToList();
        return new InterestPreview(from, to, rules.Frequency, rules.FromDay, rules.RoundRupee, lines, paid.Count, lines.Count - paid.Count,
            paid.Sum(l => l.Interest), day, ends, next, problem);
    }

    /// <summary>Works the interest out again inside the transaction and credits it in one voucher.</summary>
    public static async Task<InterestRunDetail> PostAsync(NpgsqlConnection conn, RequestContext ctx, InterestPostInput req)
    {
        ctx.Require("txn.approve");
        if (string.IsNullOrWhiteSpace(req.IdempotencyKey)) throw new DomainException("VALIDATION", "idempotencyKey is required");
        var id = await conn.InTransactionAsync(async tx =>
        {
            var replay = await conn.QuerySingleOrDefaultAsync<long?>(
                "SELECT r.id FROM sb_interest_run r JOIN voucher v ON v.id = r.voucher_id WHERE v.idempotency_key = @k", new { k = req.IdempotencyKey }, tx);
            if (replay is { } r0) return r0;

            var p = await SavingsProductAsync(conn, tx, forUpdate: true);   // one run at a time
            var rules = ParseRules(p.Rules);
            var day = await LedgerService.OpenDayAsync(conn, tx, ctx.BranchId);
            var from = await PeriodFromAsync(conn, tx, ctx.BranchId, p.Id) ?? throw new DomainException("NO_ACCOUNTS", "There are no savings accounts yet");
            if (!DueEnds(from, day, rules.Frequency).Contains(req.PeriodTo))
                throw new DomainException("PERIOD_NOT_DUE", $"Interest for the period ending {req.PeriodTo:dd-MM-yyyy} cannot be credited now");
            var rates = await RatesAsync(conn, tx, p.Id);
            if (rates.Count == 0) throw new DomainException("NO_RATE", "Set the savings interest rate first");
            var lines = (await ComputeAsync(conn, tx, ctx.BranchId, p.Id, from, req.PeriodTo, rules, rates)).Where(l => l.Interest > 0).ToList();
            var total = lines.Sum(l => l.Interest);

            PostedVoucher? voucher = null;
            if (total > 0)
            {
                var posting = new List<PostingLine> { PostingLine.Dr(ExpenseGl, total) };
                posting.AddRange(lines.Select(l => PostingLine.Cr("2101", l.Interest, l.AccountNo)));
                var label = from.Month == req.PeriodTo.Month && from.Year == req.PeriodTo.Year
                    ? req.PeriodTo.ToString("MMM yyyy", CultureInfo.InvariantCulture)
                    : $"{from.ToString("MMM yyyy", CultureInfo.InvariantCulture)} to {req.PeriodTo.ToString("MMM yyyy", CultureInfo.InvariantCulture)}";
                voucher = await LedgerService.PostAsync(conn, tx, ctx.BranchId, day, VoucherTypes.Transfer, "SB_INTEREST",
                    $"Savings interest for {label}", req.IdempotencyKey, ctx.UserId, posting);
            }
            var runId = await conn.ExecuteScalarAsync<long>(
                """
                INSERT INTO sb_interest_run (branch_id, product_id, period_from, period_to, frequency, from_day, round_rupee, accounts, total, voucher_id, run_by, business_date)
                VALUES (@b, @p, @from, @to, @freq, @day, @round, @n, @total, @v, @u, @bd) RETURNING id
                """, new
                {
                    b = ctx.BranchId, p = p.Id, from, to = req.PeriodTo, freq = rules.Frequency, day = (short)rules.FromDay, round = rules.RoundRupee,
                    n = lines.Count, total, v = voucher?.Id, u = ctx.UserId, bd = day,
                }, tx);
            foreach (var l in lines)
                await conn.ExecuteAsync(
                    """
                    INSERT INTO sb_interest_line (run_id, sub_account_id, months, interest)
                    SELECT @run, s.id, @months::jsonb, @interest FROM sub_account s WHERE s.account_no = @acct
                    """, new { run = runId, acct = l.AccountNo, months = JsonSerializer.Serialize(l.Months, JsonSerializerOptions.Web), interest = l.Interest }, tx);
            await Audit.WriteAsync(conn, tx, ctx, "SB_INTEREST_POSTED", "voucher", voucher?.VoucherNo ?? runId.ToString(),
                new { from, to = req.PeriodTo, accounts = lines.Count, total, rules.Frequency });
            return runId;
        });
        return await RunAsync(conn, ctx, id);
    }

    private sealed record RunRow(long Id, DateOnly PeriodFrom, DateOnly PeriodTo, string Frequency, int FromDay, int Accounts, decimal Total,
        string Status, long? VoucherId, string? VoucherNo, string RunBy, DateTime RunAt, DateOnly BusinessDate, string? ReversedBy,
        DateTime? ReversedAt, string? ReverseReason, long? ReverseVoucherId, string? ReverseVoucherNo);

    private const string RunSql =
        """
        SELECT r.id AS "Id", r.period_from AS "PeriodFrom", r.period_to AS "PeriodTo", r.frequency AS "Frequency", r.from_day::int AS "FromDay",
               r.accounts AS "Accounts", r.total AS "Total", r.status AS "Status", r.voucher_id AS "VoucherId", v.voucher_no AS "VoucherNo",
               coalesce(u.full_name, u.username) AS "RunBy", r.run_at AS "RunAt", r.business_date AS "BusinessDate",
               coalesce(x.full_name, x.username) AS "ReversedBy", r.reversed_at AS "ReversedAt", r.reverse_reason AS "ReverseReason",
               r.reverse_voucher_id AS "ReverseVoucherId", rv.voucher_no AS "ReverseVoucherNo"
          FROM sb_interest_run r
          JOIN app_user u ON u.id = r.run_by
          LEFT JOIN app_user x ON x.id = r.reversed_by
          LEFT JOIN voucher v ON v.id = r.voucher_id
          LEFT JOIN voucher rv ON rv.id = r.reverse_voucher_id
        """;

    private static InterestRun Map(RunRow r) => new(r.Id, r.PeriodFrom, r.PeriodTo, r.Frequency, r.FromDay, r.Accounts, r.Total, r.Status,
        r.VoucherId, r.VoucherNo, r.RunBy, r.RunAt, r.BusinessDate, r.ReversedBy, r.ReversedAt, r.ReverseReason, r.ReverseVoucherId, r.ReverseVoucherNo);

    public static async Task<IReadOnlyList<InterestRun>> RunsAsync(NpgsqlConnection conn, RequestContext ctx)
    {
        ctx.Require("account.view");
        return (await conn.QueryAsync<RunRow>(RunSql + " WHERE r.branch_id = @b ORDER BY r.period_to DESC, r.id DESC", new { b = ctx.BranchId })).Select(Map).ToList();
    }

    private sealed record LineRow(string AccountNo, long MemberId, string MemberNo, string MemberName, string? MemberNameKn, DateOnly? DateOfBirth,
        decimal Balance, string Months, decimal Interest);

    public static async Task<InterestRunDetail> RunAsync(NpgsqlConnection conn, RequestContext ctx, long id)
    {
        ctx.Require("account.view");
        var run = await conn.QuerySingleOrDefaultAsync<RunRow>(RunSql + " WHERE r.id = @id AND r.branch_id = @b", new { id, b = ctx.BranchId })
                  ?? throw DomainException.NotFound("Interest run");
        var lines = (await conn.QueryAsync<LineRow>(
            """
            SELECT s.account_no AS "AccountNo", m.id AS "MemberId", m.member_no AS "MemberNo", m.name_en AS "MemberName", m.name_kn AS "MemberNameKn",
                   m.date_of_birth AS "DateOfBirth", coalesce(ab.balance, 0) AS "Balance", l.months::text AS "Months", l.interest AS "Interest"
              FROM sb_interest_line l JOIN sub_account s ON s.id = l.sub_account_id JOIN member m ON m.id = s.member_id
              LEFT JOIN account_balance ab ON ab.sub_account_id = s.id
             WHERE l.run_id = @id ORDER BY s.account_no
            """, new { id })).Select(l => new InterestLine(l.AccountNo, l.MemberId, l.MemberNo, l.MemberName, l.MemberNameKn,
                l.DateOfBirth is { } d && d.AddYears(60) <= run.PeriodTo, l.Balance,
                JsonSerializer.Deserialize<List<InterestMonth>>(l.Months, JsonSerializerOptions.Web) ?? [], l.Interest)).ToList();
        var latest = await conn.ExecuteScalarAsync<long?>(
            "SELECT id FROM sb_interest_run WHERE branch_id = @b AND status = 'POSTED' ORDER BY period_to DESC LIMIT 1", new { b = ctx.BranchId });
        return new InterestRunDetail(Map(run), lines, run.Status == "POSTED" && latest == run.Id && ctx.Can("txn.approve"));
    }

    /// <summary>Takes back the latest run (a wrong rate, say); its period can then be run again.</summary>
    public static async Task<InterestRunDetail> ReverseAsync(NpgsqlConnection conn, RequestContext ctx, long id, InterestReverseInput req)
    {
        ctx.Require("txn.approve");
        var reason = string.IsNullOrWhiteSpace(req.Reason) ? throw new DomainException("VALIDATION", "say why the run is being taken back") : req.Reason.Trim();
        await conn.InTransactionAsync(async tx =>
        {
            var day = await LedgerService.OpenDayAsync(conn, tx, ctx.BranchId);
            var run = await conn.QuerySingleOrDefaultAsync<(long Id, string Status, long? VoucherId, short ProductId)?>(
                "SELECT id, status, voucher_id, product_id FROM sb_interest_run WHERE id = @id AND branch_id = @b FOR UPDATE",
                new { id, b = ctx.BranchId }, tx) ?? throw DomainException.NotFound("Interest run");
            var r = run;
            if (r.Status != "POSTED") throw DomainException.Conflict("RUN_REVERSED", "This run has already been taken back");
            var later = await conn.ExecuteScalarAsync<bool>(
                "SELECT EXISTS (SELECT 1 FROM sb_interest_run x JOIN sb_interest_run me ON me.id = @id WHERE x.branch_id = me.branch_id AND x.product_id = me.product_id AND x.status = 'POSTED' AND x.period_to > me.period_to)",
                new { id }, tx);
            if (later) throw DomainException.Conflict("NOT_LATEST_RUN", "Take back the later runs first");
            PostedVoucher? back = null;
            if (r.VoucherId is { } v) back = await LedgerService.ReverseAsync(conn, tx, v, day, ctx.UserId, $"Savings interest run taken back: {reason}");
            await conn.ExecuteAsync(
                "UPDATE sb_interest_run SET status = 'REVERSED', reversed_by = @u, reversed_at = now(), reverse_reason = @reason, reverse_voucher_id = @v WHERE id = @id",
                new { u = ctx.UserId, reason, v = back?.Id, id }, tx);
            await Audit.WriteAsync(conn, tx, ctx, "SB_INTEREST_REVERSED", "voucher", back?.VoucherNo ?? id.ToString(), new { run = id, reason });
            return 0;
        });
        return await RunAsync(conn, ctx, id);
    }
}

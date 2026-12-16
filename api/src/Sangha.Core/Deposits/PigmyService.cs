using Dapper;
using Npgsql;
using Sangha.Core.Common;
using Sangha.Core.Data;
using Sangha.Core.Ledger;
using Sangha.Core.Loans;

namespace Sangha.Core.Deposits;

// ---------------------------------------------------------------------------
// Pigmy (daily deposit). An agent collects small amounts from members every
// day. Each amount is credited to the member at once and sits as cash with
// the agent (3103) until a cashier receives it. Interest is on daily balances,
// paid at closure. Agents earn a commission on what they collect each month.
// ---------------------------------------------------------------------------

public sealed record PgScheme(string Code, string NameEn, string NameKn, int Months, decimal Rate, decimal MinDaily,
    int PrematureMinMonths, decimal PrematureDeduction, decimal PrematureRateCut, bool IsActive, short Sort, int CommissionRecoveryMonths = 6);

public sealed record PgAgent(int Id, long UserId, string Username, string FullName, string? Phone, string AccountNo, long? MemberId,
    string? MemberNo, string? MemberName, decimal CommissionPct, decimal SecurityDeposit, string? Area, bool IsActive, DateOnly JoinedOn,
    decimal CashHeld, int Accounts, decimal TodayCollected, int TodayCount);

public sealed record PgAgentInput(long UserId, long? MemberId, decimal CommissionPct, decimal SecurityDeposit, string? Area, bool IsActive = true);

public sealed record PgAgentCandidate(long UserId, string Username, string FullName);

public sealed record PgOpenInput(long MemberId, string SchemeCode, decimal DailyAmount, int AgentId);

/// <summary>TakenAt is set when the agent's phone had no signal and sends the collection later.</summary>
public sealed record PgCollectInput(string AccountNo, decimal Amount, string IdempotencyKey, DateTimeOffset? TakenAt = null);
public sealed record PgCollectResult(long VoucherId, string VoucherNo, string AccountNo, decimal Amount, decimal Balance, decimal TodayTotal);

public sealed record PgSheetLine(string AccountNo, decimal Amount);
public sealed record PgSheetInput(int AgentId, IReadOnlyList<PgSheetLine> Lines, string IdempotencyKey);
public sealed record PgSheetResult(long VoucherId, string VoucherNo, int Count, decimal Total);

public sealed record PgRouteItem(string AccountNo, long MemberId, string MemberNo, string MemberName, string? MemberNameKn, string? Phone,
    decimal DailyAmount, decimal Balance, decimal TodayAmount, DateOnly? LastCollectedOn, DateOnly MaturityDate, bool Matured);

public sealed record PgRoute(int AgentId, string AgentName, string? Area, DateOnly Day, IReadOnlyList<PgRouteItem> Items,
    decimal TodayTotal, int TodayCount, decimal CashHeld);

public sealed record PgCollection(long Id, DateOnly CollectedOn, decimal Amount, string Mode, string AgentName, long VoucherId, string VoucherNo,
    string EnteredBy, DateTime EnteredAt, bool Reversed);

public sealed record PgClosureQuote(string Type, DateOnly ClosingOn, int MonthsHeld, decimal Deposited, decimal RateApplied, string Basis,
    decimal Interest, decimal Deduction, decimal Payable, string? Blocker);

public sealed record PgView(string AccountNo, string Status, long MemberId, string MemberNo, string MemberName, string? MemberNameKn, string? Phone,
    string SchemeCode, string SchemeNameEn, string SchemeNameKn, decimal DailyAmount, int Months, decimal Rate, DateOnly OpenedOn,
    DateOnly MaturityDate, decimal Balance, int AgentId, string AgentName, int DaysCollected, DateOnly? LastCollectedOn, decimal InterestSoFar,
    DateOnly? ClosedOn, string? ClosureType, decimal InterestPaid, decimal Deduction, long? CloseVoucherId, string? CloseVoucherNo,
    PgClosureQuote? Closure, IReadOnlyList<PgCollection> Collections, DateOnly BusinessDate);

public sealed record PgCloseInput(string To, string IdempotencyKey);
public sealed record PgCloseResult(long VoucherId, string VoucherNo, decimal Payable);

public sealed record PgListQuery(string? View = null, string? Q = null, int? AgentId = null);
public sealed record PgListItem(string AccountNo, long MemberId, string MemberNo, string MemberName, string? MemberNameKn, string SchemeCode,
    int AgentId, string AgentName, decimal DailyAmount, DateOnly OpenedOn, DateOnly MaturityDate, decimal Balance, DateOnly? LastCollectedOn,
    int DaysSinceCollection, string Status, DateOnly? ClosedOn);
public sealed record PgListResult(IReadOnlyList<PgListItem> Items, int Count, decimal TotalBalance, DateOnly BusinessDate,
    int Active, int Idle, int Matured, int Closed);

public sealed record PgHandoverInput(decimal Counted, string? Remarks, string IdempotencyKey);
public sealed record PgHandoverResult(long VoucherId, string VoucherNo, decimal Held, decimal Counted, decimal Short, decimal Excess);

public sealed record PgDaySheet(int AgentId, string AgentName, string? Area, DateOnly Day, IReadOnlyList<PgDaySheetRow> Rows, decimal Total);
public sealed record PgDaySheetRow(string AccountNo, string MemberNo, string MemberName, string? MemberNameKn, decimal Amount, string Mode, DateTime EnteredAt, string VoucherNo);

public sealed record PgMoveInput(int ToAgentId, IReadOnlyList<string>? AccountNos);
public sealed record PgMoveResult(int Moved, string ToAgent);
public sealed record PgSummaryRow(int AgentId, string AgentName, string? Area, string BranchCode, int DaysWorked, int Collections, int Accounts,
    decimal Collected, decimal HandedOver, decimal Short, decimal Excess, decimal HeldNow);
public sealed record PgSummaryDay(DateOnly Day, int Collections, decimal Collected);
public sealed record PgSummary(DateOnly From, DateOnly To, bool AllBranches, IReadOnlyList<PgSummaryRow> Agents, IReadOnlyList<PgSummaryDay> Days,
    decimal Collected, decimal HandedOver, decimal Short, decimal Excess, decimal HeldNow);

/// <summary>Gross is the share of the month's collections; Recovery is taken back for accounts closed early; Amount is what is paid.</summary>
public sealed record PgCommissionRow(int AgentId, string AgentName, DateOnly Month, decimal Collected, decimal Pct, decimal Gross, decimal Recovery, decimal Amount,
    long? Id, string? VoucherNo, DateOnly? PaidOn, string? PaidVia, string? PaidVoucherNo, bool CanPayToSavings);
public sealed record PgCommissionMonth(DateOnly Month, bool Posted, IReadOnlyList<PgCommissionRow> Rows, decimal Total);
public sealed record PgCommissionPayInput(string Via, string IdempotencyKey);

public static class PigmyMath
{
    public static decimal Round(decimal v) => Math.Round(v, 2, MidpointRounding.AwayFromZero);

    /// <summary>
    /// Interest on daily balances: each amount earns from the day it came in. Up to maturity at the account's rate;
    /// days after maturity at the after-maturity rate on everything held.
    /// </summary>
    public static decimal Interest(IEnumerable<(DateOnly On, decimal Amount)> collections, DateOnly closing, DateOnly maturity, decimal rate, decimal afterRate = 0)
    {
        var until = closing < maturity ? closing : maturity;
        decimal sum = 0, held = 0;
        foreach (var (on, amount) in collections)
        {
            held += amount;
            var days = until.DayNumber - on.DayNumber;
            if (days > 0) sum += amount * days * rate / 36500m;
        }
        if (closing > maturity && afterRate > 0) sum += held * (closing.DayNumber - maturity.DayNumber) * afterRate / 36500m;
        return Round(sum);
    }

    /// <summary>Whole months from opening to the given day.</summary>
    public static int MonthsHeld(DateOnly opened, DateOnly day)
    {
        var m = (day.Year - opened.Year) * 12 + day.Month - opened.Month;
        if (day < opened.AddMonths(m)) m--;
        return Math.Max(0, m);
    }
}

public static class PigmyService
{
    private const string PgGl = "2104", AgentCashGl = "3103", CashGl = "3102", InterestGl = "5104",
        CommissionGl = "5303", PayableGl = "2409", DeductionGl = "4408", ShortGl = "3705", ExcessGl = "2408";
    /// <summary>An account not collected from for this many days shows as idle.</summary>
    public const int IdleDays = 7;
    /// <summary>One collection may not be more than this many days' amount: larger sums go through the counter.</summary>
    public const int MaxDaysAtOnce = 31;

    // ---------------- Schemes ----------------

    public static async Task<IReadOnlyList<PgScheme>> SchemesAsync(NpgsqlConnection conn, NpgsqlTransaction? tx = null) =>
        (await conn.QueryAsync<PgScheme>(
            """
            SELECT code AS "Code", name_en AS "NameEn", name_kn AS "NameKn", months AS "Months", rate AS "Rate", min_daily AS "MinDaily",
                   premature_min_months AS "PrematureMinMonths", premature_deduction AS "PrematureDeduction", premature_rate_cut AS "PrematureRateCut",
                   is_active AS "IsActive", sort AS "Sort", commission_recovery_months AS "CommissionRecoveryMonths"
              FROM pg_scheme ORDER BY sort, code
            """, transaction: tx)).ToList();

    public static async Task<PgScheme> SaveSchemeAsync(NpgsqlConnection conn, RequestContext ctx, string? code, PgScheme s)
    {
        ctx.Require("settings.edit");
        var key = (code ?? s.Code).Trim().ToUpperInvariant();
        if (string.IsNullOrWhiteSpace(s.NameEn) || string.IsNullOrWhiteSpace(s.NameKn)) throw new DomainException("VALIDATION", "give the scheme a name in both languages");
        if (s.Months is < 3 or > 120) throw new DomainException("VALIDATION", "months must be 3 to 120");
        if (s.Rate is < 0 or >= 20) throw new DomainException("VALIDATION", "rate must be under 20%");
        if (s.MinDaily <= 0) throw new DomainException("VALIDATION", "the smallest daily amount must be more than zero");
        if (s.PrematureDeduction is < 0 or > 10 || s.PrematureRateCut is < 0 or > 10) throw new DomainException("VALIDATION", "early closure charges must be 0 to 10");
        if (s.CommissionRecoveryMonths is < 0 or > 60) throw new DomainException("VALIDATION", "commission recovery months must be 0 to 60");
        await conn.ExecuteAsync(
            """
            INSERT INTO pg_scheme (code, name_en, name_kn, months, rate, min_daily, premature_min_months, premature_deduction, premature_rate_cut, is_active, sort, commission_recovery_months)
            VALUES (@key, @NameEn, @NameKn, @Months, @Rate, @MinDaily, @PrematureMinMonths, @PrematureDeduction, @PrematureRateCut, @IsActive, @Sort, @CommissionRecoveryMonths)
            ON CONFLICT (code) DO UPDATE SET name_en = EXCLUDED.name_en, name_kn = EXCLUDED.name_kn, months = EXCLUDED.months, rate = EXCLUDED.rate,
                min_daily = EXCLUDED.min_daily, premature_min_months = EXCLUDED.premature_min_months, premature_deduction = EXCLUDED.premature_deduction,
                premature_rate_cut = EXCLUDED.premature_rate_cut, is_active = EXCLUDED.is_active, sort = EXCLUDED.sort,
                commission_recovery_months = EXCLUDED.commission_recovery_months
            """, new { key, s.NameEn, s.NameKn, s.Months, s.Rate, s.MinDaily, s.PrematureMinMonths, s.PrematureDeduction, s.PrematureRateCut, s.IsActive, s.Sort, s.CommissionRecoveryMonths });
        await Audit.WriteAsync(conn, null, ctx, code is null ? "PIGMY_SCHEME_ADDED" : "PIGMY_SCHEME_CHANGED", "pg_scheme", key, s);
        return (await SchemesAsync(conn)).First(x => x.Code == key);
    }

    // ---------------- Agents ----------------

    private const string AgentSelect =
        """
        SELECT a.id AS "Id", a.user_id AS "UserId", u.username AS "Username", u.full_name AS "FullName", u.phone AS "Phone", s.account_no AS "AccountNo",
               a.member_id AS "MemberId", m.member_no AS "MemberNo", m.name_en AS "MemberName", a.commission_pct AS "CommissionPct",
               a.security_deposit AS "SecurityDeposit", a.area AS "Area", a.is_active AS "IsActive", a.joined_on AS "JoinedOn",
               coalesce(ab.balance, 0) AS "CashHeld",
               (SELECT count(*)::int FROM pg_account p WHERE p.agent_id = a.id AND p.status = 'ACTIVE') AS "Accounts",
               coalesce((SELECT sum(c.amount) FROM pg_collection c WHERE c.agent_id = a.id AND c.collected_on = @day), 0) AS "TodayCollected",
               (SELECT count(*)::int FROM pg_collection c WHERE c.agent_id = a.id AND c.collected_on = @day) AS "TodayCount"
          FROM pg_agent a
          JOIN app_user u ON u.id = a.user_id
          JOIN sub_account s ON s.id = a.sub_account_id
          LEFT JOIN account_balance ab ON ab.sub_account_id = s.id
          LEFT JOIN member m ON m.id = a.member_id
        """;

    private static async Task<DateOnly> DayAsync(NpgsqlConnection conn, NpgsqlTransaction? tx, short branchId) =>
        await conn.QuerySingleOrDefaultAsync<DateOnly?>(
            "SELECT business_date FROM business_day WHERE branch_id = @branchId ORDER BY business_date DESC LIMIT 1", new { branchId }, tx)
        ?? DateOnly.FromDateTime(DateTime.Today);

    public static async Task<IReadOnlyList<PgAgent>> AgentsAsync(NpgsqlConnection conn, RequestContext ctx)
    {
        if (!ctx.Can("member.view") && !ctx.Can("cash.handle")) throw DomainException.Forbidden("You cannot see the pigmy agents");
        var day = await DayAsync(conn, null, ctx.BranchId);
        return (await conn.QueryAsync<PgAgent>(AgentSelect + " WHERE a.branch_id = @b ORDER BY a.is_active DESC, u.full_name", new { b = ctx.BranchId, day })).ToList();
    }

    /// <summary>Staff with the pigmy agent role at this branch who are not agents yet.</summary>
    public static async Task<IReadOnlyList<PgAgentCandidate>> CandidatesAsync(NpgsqlConnection conn, RequestContext ctx)
    {
        ctx.Require("pigmy.manage");
        return (await conn.QueryAsync<PgAgentCandidate>(
            """
            SELECT u.id AS "UserId", u.username AS "Username", u.full_name AS "FullName"
              FROM app_user u JOIN user_branch_role r ON r.user_id = u.id AND r.branch_id = @b AND r.role_code = 'AGENT'
             WHERE NOT EXISTS (SELECT 1 FROM pg_agent a WHERE a.user_id = u.id AND a.branch_id = @b)
             ORDER BY u.full_name
            """, new { b = ctx.BranchId })).ToList();
    }

    public static async Task<PgAgent> SaveAgentAsync(NpgsqlConnection conn, RequestContext ctx, int? id, PgAgentInput req)
    {
        ctx.Require("pigmy.manage");
        if (req.CommissionPct is < 0 or > 10) throw new DomainException("VALIDATION", "commission must be 0 to 10%");
        if (req.SecurityDeposit < 0) throw new DomainException("VALIDATION", "security deposit cannot be negative");
        var agentId = await conn.InTransactionAsync(async tx =>
        {
            var day = await DayAsync(conn, tx, ctx.BranchId);
            if (req.MemberId is { } mid && !await conn.ExecuteScalarAsync<bool>("SELECT EXISTS (SELECT 1 FROM member WHERE id = @mid)", new { mid }, tx))
                throw DomainException.NotFound("Member");
            if (id is { } existing)
            {
                var n = await conn.ExecuteAsync(
                    """
                    UPDATE pg_agent SET member_id = @MemberId, commission_pct = @CommissionPct, security_deposit = @SecurityDeposit, area = @Area, is_active = @IsActive
                     WHERE id = @existing AND branch_id = @b
                    """, new { req.MemberId, req.CommissionPct, req.SecurityDeposit, Area = req.Area?.Trim(), req.IsActive, existing, b = ctx.BranchId }, tx);
                if (n == 0) throw DomainException.NotFound("Agent");
                if (!req.IsActive && await conn.ExecuteScalarAsync<bool>("SELECT EXISTS (SELECT 1 FROM pg_account WHERE agent_id = @existing AND status = 'ACTIVE')", new { existing }, tx))
                    throw DomainException.Conflict("AGENT_HAS_ACCOUNTS", "Move this agent's accounts to another agent before stopping them");
                await Audit.WriteAsync(conn, tx, ctx, "PIGMY_AGENT_CHANGED", "pg_agent", existing.ToString(), req);
                return existing;
            }
            var user = await conn.QuerySingleOrDefaultAsync<(long Id, string Name)>(
                """
                SELECT u.id, u.full_name FROM app_user u JOIN user_branch_role r ON r.user_id = u.id AND r.branch_id = @b AND r.role_code = 'AGENT'
                 WHERE u.id = @uid
                """, new { uid = req.UserId, b = ctx.BranchId }, tx);
            if (user.Name is null) throw new DomainException("NOT_AN_AGENT", "Give this person the pigmy agent role at this branch first (Staff users)");
            if (await conn.ExecuteScalarAsync<bool>("SELECT EXISTS (SELECT 1 FROM pg_agent WHERE user_id = @uid AND branch_id = @b)", new { uid = req.UserId, b = ctx.BranchId }, tx))
                throw DomainException.Conflict("ALREADY_AGENT", "This person is already an agent here");
            var subId = await conn.ExecuteScalarAsync<long>(
                """
                INSERT INTO sub_account (account_no, branch_id, owner_type, user_id, owner_name, control_gl_code, opened_on)
                VALUES (next_account_no('AG', @b), @b, 'AGENT', @uid, @name, @gl, @day) RETURNING id
                """, new { b = ctx.BranchId, uid = req.UserId, name = user.Name, gl = AgentCashGl, day }, tx);
            var newId = await conn.ExecuteScalarAsync<int>(
                """
                INSERT INTO pg_agent (user_id, branch_id, sub_account_id, member_id, commission_pct, security_deposit, area, is_active, joined_on)
                VALUES (@uid, @b, @subId, @MemberId, @CommissionPct, @SecurityDeposit, @Area, true, @day) RETURNING id
                """, new { uid = req.UserId, b = ctx.BranchId, subId, req.MemberId, req.CommissionPct, req.SecurityDeposit, Area = req.Area?.Trim(), day }, tx);
            await Audit.WriteAsync(conn, tx, ctx, "PIGMY_AGENT_ADDED", "pg_agent", newId.ToString(), new { user = user.Name, req.CommissionPct });
            return newId;
        });
        var d = await DayAsync(conn, null, ctx.BranchId);
        return await conn.QuerySingleAsync<PgAgent>(AgentSelect + " WHERE a.id = @agentId", new { agentId, day = d });
    }

    // ---------------- Opening ----------------

    public static async Task<PgView> OpenAsync(NpgsqlConnection conn, RequestContext ctx, PgOpenInput req)
    {
        ctx.Require("account.open");
        var accountNo = await conn.InTransactionAsync(async tx =>
        {
            var day = await LedgerService.OpenDayAsync(conn, tx, ctx.BranchId);
            var member = await conn.QuerySingleOrDefaultAsync<(long Id, string NameEn, string Status, short Branch)>(
                "SELECT id, name_en, status, home_branch_id FROM member WHERE id = @id", new { id = req.MemberId }, tx);
            if (member.NameEn is null) throw DomainException.NotFound("Member");
            if (member.Status != "ACTIVE") throw DomainException.Conflict("MEMBER_NOT_ACTIVE", "This member is not active");
            if (member.Branch != ctx.BranchId) throw new DomainException("OTHER_BRANCH_MEMBER", "Open the pigmy account at the member's home branch");
            var scheme = (await SchemesAsync(conn, tx)).FirstOrDefault(s => s.Code == req.SchemeCode && s.IsActive)
                         ?? throw new DomainException("VALIDATION", "choose a pigmy scheme");
            if (req.DailyAmount < scheme.MinDaily) throw new DomainException("VALIDATION", $"the daily amount must be at least ₹{scheme.MinDaily:0}");
            if (decimal.Round(req.DailyAmount, 2) != req.DailyAmount) throw new DomainException("VALIDATION", "amounts have at most two decimals");
            var agentOk = await conn.ExecuteScalarAsync<bool>(
                "SELECT EXISTS (SELECT 1 FROM pg_agent WHERE id = @id AND branch_id = @b AND is_active)", new { id = req.AgentId, b = ctx.BranchId }, tx);
            if (!agentOk) throw new DomainException("VALIDATION", "choose an active agent of this branch");
            var product = await conn.QuerySingleOrDefaultAsync<(short Id, string Prefix)>(
                "SELECT id, account_prefix FROM product WHERE kind = 'PIGMY' AND is_active ORDER BY id LIMIT 1", transaction: tx);
            if (product.Prefix is null) throw DomainException.NotFound("Pigmy deposit product");
            var subId = await conn.ExecuteScalarAsync<long>(
                """
                INSERT INTO sub_account (account_no, branch_id, owner_type, member_id, product_id, owner_name, control_gl_code, opened_on)
                VALUES (next_account_no(@prefix, @b), @b, 'MEMBER', @memberId, @productId, @owner, @gl, @day) RETURNING id
                """, new { prefix = product.Prefix, b = ctx.BranchId, memberId = member.Id, productId = product.Id, owner = member.NameEn, gl = PgGl, day }, tx);
            var no = await conn.ExecuteScalarAsync<string>("SELECT account_no FROM sub_account WHERE id = @subId", new { subId }, tx);
            await conn.ExecuteAsync(
                """
                INSERT INTO pg_account (sub_account_id, scheme_code, member_id, agent_id, daily_amount, months, rate, opened_on, maturity_date, opened_by)
                VALUES (@subId, @scheme, @member, @agent, @daily, @months, @rate, @day, @maturity, @u)
                """, new { subId, scheme = scheme.Code, member = member.Id, agent = req.AgentId, daily = req.DailyAmount, months = scheme.Months,
                    rate = scheme.Rate, day, maturity = day.AddMonths(scheme.Months), u = ctx.UserId }, tx);
            await Audit.WriteAsync(conn, tx, ctx, "PIGMY_OPENED", "sub_account", no,
                new { scheme = scheme.Code, daily = req.DailyAmount, agent = req.AgentId, rate = scheme.Rate });
            return no!;
        });
        return await GetAsync(conn, ctx, accountNo);
    }

    // ---------------- Collecting ----------------

    private sealed record Target(long SubAccountId, string AccountNo, short BranchId, string Status, int AgentId, long AgentUserId, string AgentAccountNo,
        decimal DailyAmount, DateOnly MaturityDate, string MemberName);

    private const string TargetSelect =
        """
        SELECT p.sub_account_id AS "SubAccountId", s.account_no AS "AccountNo", s.branch_id AS "BranchId", p.status AS "Status", p.agent_id AS "AgentId",
               a.user_id AS "AgentUserId", ag.account_no AS "AgentAccountNo", p.daily_amount AS "DailyAmount", p.maturity_date AS "MaturityDate",
               s.owner_name AS "MemberName"
          FROM pg_account p
          JOIN sub_account s  ON s.id = p.sub_account_id
          JOIN pg_agent a     ON a.id = p.agent_id
          JOIN sub_account ag ON ag.id = a.sub_account_id
        """;

    private static void CheckAmount(Target t, decimal amount, DateOnly day)
    {
        if (t.Status != "ACTIVE") throw DomainException.Conflict("PIGMY_CLOSED", $"{t.AccountNo} is closed");
        if (day >= t.MaturityDate) throw DomainException.Conflict("PIGMY_MATURED", $"{t.AccountNo} has matured; close it at the office");
        if (amount <= 0 || decimal.Round(amount, 2) != amount) throw new DomainException("INVALID_AMOUNT", "enter an amount in rupees and paise");
        if (amount > t.DailyAmount * MaxDaysAtOnce)
            throw new DomainException("TOO_MUCH_AT_ONCE", $"₹{amount:0.00} is more than {MaxDaysAtOnce} days for {t.AccountNo}; take larger amounts at the counter");
    }

    /// <summary>An agent collects from one member in the field (or staff enter it for the agent).</summary>
    private static readonly TimeZoneInfo Ist = TimeZoneInfo.FindSystemTimeZoneById("Asia/Kolkata");

    public static async Task<PgCollectResult> CollectAsync(NpgsqlConnection conn, RequestContext ctx, PgCollectInput req)
    {
        if (!ctx.Can("pigmy.collect") && !ctx.Can("txn.post")) throw DomainException.Forbidden("You cannot take pigmy collections");
        if (string.IsNullOrWhiteSpace(req.IdempotencyKey)) throw new DomainException("VALIDATION", "idempotencyKey is required");
        return await conn.InTransactionAsync(async tx =>
        {
            var t = await conn.QuerySingleOrDefaultAsync<Target>(TargetSelect + " WHERE s.account_no = @a FOR UPDATE OF p", new { a = req.AccountNo }, tx)
                    ?? throw DomainException.NotFound("Pigmy account");
            if (t.BranchId != ctx.BranchId) throw new DomainException("OTHER_BRANCH_ACCOUNT", "This pigmy account belongs to another branch");
            // An agent collects only for their own members
            if (!ctx.Can("txn.post") && t.AgentUserId != ctx.UserId) throw DomainException.Forbidden("This member is on another agent's list");
            var replay = await conn.QuerySingleOrDefaultAsync<(long Id, string No)>("SELECT id, voucher_no FROM voucher WHERE idempotency_key = @k", new { k = req.IdempotencyKey }, tx);
            var day = await LedgerService.OpenDayAsync(conn, tx, ctx.BranchId);
            if (replay.No is null)
            {
                CheckAmount(t, req.Amount, day);
                var takenAt = req.TakenAt is { } ta && ta < DateTimeOffset.UtcNow.AddMinutes(-5) && ta > DateTimeOffset.UtcNow.AddDays(-10) ? ta.ToUniversalTime() : (DateTimeOffset?)null;
                var when = takenAt is { } w ? $", taken {TimeZoneInfo.ConvertTime(w, Ist):dd-MM HH:mm} without signal" : "";
                var v = await LedgerService.PostAsync(conn, tx, ctx.BranchId, day, VoucherTypes.Receipt, "PG_COLLECT",
                    $"Pigmy {t.AccountNo} ({t.MemberName}): ₹{req.Amount:0.00} collected{when}", req.IdempotencyKey, ctx.UserId,
                    [PostingLine.Dr(AgentCashGl, req.Amount, t.AgentAccountNo), PostingLine.Cr(PgGl, req.Amount, t.AccountNo)]);
                await conn.ExecuteAsync(
                    "INSERT INTO pg_collection (sub_account_id, agent_id, collected_on, amount, mode, voucher_id, entered_by, taken_at) VALUES (@s, @a, @day, @amt, 'FIELD', @v, @u, @takenAt)",
                    new { s = t.SubAccountId, a = t.AgentId, day, amt = req.Amount, v = v.Id, u = ctx.UserId, takenAt }, tx);
                replay = (v.Id, v.VoucherNo);
            }
            var balance = await conn.ExecuteScalarAsync<decimal>("SELECT coalesce(balance, 0) FROM account_balance WHERE sub_account_id = @s", new { s = t.SubAccountId }, tx);
            var today = await conn.ExecuteScalarAsync<decimal>("SELECT coalesce(sum(amount), 0) FROM pg_collection WHERE agent_id = @a AND collected_on = @day", new { a = t.AgentId, day }, tx);
            return new PgCollectResult(replay.Id, replay.No, t.AccountNo, req.Amount, balance, today);
        });
    }

    /// <summary>A clerk enters an agent's day from the agent's book: one voucher for all of it.</summary>
    public static async Task<PgSheetResult> SheetAsync(NpgsqlConnection conn, RequestContext ctx, PgSheetInput req)
    {
        ctx.Require("txn.post");
        if (string.IsNullOrWhiteSpace(req.IdempotencyKey)) throw new DomainException("VALIDATION", "idempotencyKey is required");
        var lines = req.Lines.Where(l => l.Amount != 0).ToList();
        if (lines.Count == 0) throw new DomainException("VALIDATION", "enter at least one amount");
        if (lines.Select(l => l.AccountNo).Distinct().Count() != lines.Count) throw new DomainException("VALIDATION", "each account appears once on the sheet");
        return await conn.InTransactionAsync(async tx =>
        {
            var replay = await conn.QuerySingleOrDefaultAsync<(long Id, string No)>("SELECT id, voucher_no FROM voucher WHERE idempotency_key = @k", new { k = req.IdempotencyKey }, tx);
            if (replay.No is not null)
                return new PgSheetResult(replay.Id, replay.No, lines.Count, lines.Sum(l => l.Amount));
            var day = await LedgerService.OpenDayAsync(conn, tx, ctx.BranchId);
            var targets = (await conn.QueryAsync<Target>(TargetSelect + " WHERE s.account_no = ANY(@a) FOR UPDATE OF p",
                new { a = lines.Select(l => l.AccountNo).ToArray() }, tx)).ToDictionary(t => t.AccountNo);
            var agent = await conn.QuerySingleOrDefaultAsync<(int Id, string AccountNo, string Name)>(
                "SELECT a.id, s.account_no, u.full_name FROM pg_agent a JOIN sub_account s ON s.id = a.sub_account_id JOIN app_user u ON u.id = a.user_id WHERE a.id = @id AND a.branch_id = @b",
                new { id = req.AgentId, b = ctx.BranchId }, tx);
            if (agent.AccountNo is null) throw DomainException.NotFound("Agent");
            var posting = new List<PostingLine>();
            foreach (var l in lines)
            {
                var t = targets.GetValueOrDefault(l.AccountNo) ?? throw DomainException.NotFound($"Pigmy account {l.AccountNo}");
                if (t.AgentId != agent.Id) throw new DomainException("OTHER_AGENT", $"{t.AccountNo} is on another agent's list");
                CheckAmount(t, l.Amount, day);
                posting.Add(PostingLine.Cr(PgGl, l.Amount, t.AccountNo));
            }
            var total = lines.Sum(l => l.Amount);
            posting.Insert(0, PostingLine.Dr(AgentCashGl, total, agent.AccountNo));
            var v = await LedgerService.PostAsync(conn, tx, ctx.BranchId, day, VoucherTypes.Receipt, "PG_COLLECT",
                $"Pigmy collection sheet of {agent.Name}: {lines.Count} accounts, ₹{total:0.00}", req.IdempotencyKey, ctx.UserId, posting);
            foreach (var l in lines)
                await conn.ExecuteAsync(
                    "INSERT INTO pg_collection (sub_account_id, agent_id, collected_on, amount, mode, voucher_id, entered_by) VALUES (@s, @a, @day, @amt, 'SHEET', @v, @u)",
                    new { s = targets[l.AccountNo].SubAccountId, a = agent.Id, day, amt = l.Amount, v = v.Id, u = ctx.UserId }, tx);
            await Audit.WriteAsync(conn, tx, ctx, "PIGMY_SHEET", "voucher", v.VoucherNo, new { agent = agent.Name, count = lines.Count, total });
            return new PgSheetResult(v.Id, v.VoucherNo, lines.Count, total);
        });
    }

    /// <summary>An agent's list for the day: their members with what each has given today.</summary>
    public static async Task<PgRoute> RouteAsync(NpgsqlConnection conn, RequestContext ctx, int? agentId)
    {
        var day = await DayAsync(conn, null, ctx.BranchId);
        PgAgent? agent;
        if (agentId is { } id)
        {
            if (!ctx.Can("txn.post")) throw DomainException.Forbidden("You can see only your own list");
            agent = await conn.QuerySingleOrDefaultAsync<PgAgent>(AgentSelect + " WHERE a.id = @id AND a.branch_id = @b", new { id, b = ctx.BranchId, day });
        }
        else
        {
            ctx.Require("pigmy.collect");
            agent = await conn.QuerySingleOrDefaultAsync<PgAgent>(AgentSelect + " WHERE a.user_id = @u AND a.branch_id = @b", new { u = ctx.UserId, b = ctx.BranchId, day });
        }
        if (agent is null) throw DomainException.NotFound("Agent");
        var items = (await conn.QueryAsync<PgRouteItem>(
            """
            SELECT s.account_no AS "AccountNo", m.id AS "MemberId", m.member_no AS "MemberNo", m.name_en AS "MemberName", m.name_kn AS "MemberNameKn",
                   m.phone AS "Phone", p.daily_amount AS "DailyAmount", coalesce(ab.balance, 0) AS "Balance",
                   coalesce((SELECT sum(c.amount) FROM pg_collection c WHERE c.sub_account_id = p.sub_account_id AND c.collected_on = @day), 0) AS "TodayAmount",
                   (SELECT max(c.collected_on) FROM pg_collection c WHERE c.sub_account_id = p.sub_account_id) AS "LastCollectedOn",
                   p.maturity_date AS "MaturityDate", p.maturity_date <= @day AS "Matured"
              FROM pg_account p
              JOIN sub_account s ON s.id = p.sub_account_id
              JOIN member m ON m.id = p.member_id
              LEFT JOIN account_balance ab ON ab.sub_account_id = s.id
             WHERE p.agent_id = @a AND p.status = 'ACTIVE'
             ORDER BY m.name_en
            """, new { a = agent.Id, day })).ToList();
        return new PgRoute(agent.Id, agent.FullName, agent.Area, day, items, agent.TodayCollected, agent.TodayCount, agent.CashHeld);
    }

    /// <summary>What an agent collected on a day, for the printed collection sheet.</summary>
    public static async Task<PgDaySheet> DaySheetAsync(NpgsqlConnection conn, RequestContext ctx, int agentId, DateOnly day)
    {
        var agent = await conn.QuerySingleOrDefaultAsync<(int Id, long UserId, string Name, string? Area)>(
            "SELECT a.id, a.user_id, u.full_name, a.area FROM pg_agent a JOIN app_user u ON u.id = a.user_id WHERE a.id = @agentId AND a.branch_id = @b",
            new { agentId, b = ctx.BranchId }) ;
        if (agent.Name is null) throw DomainException.NotFound("Agent");
        if (!ctx.Can("member.view") && agent.UserId != ctx.UserId) throw DomainException.Forbidden("You can see only your own collections");
        var rows = (await conn.QueryAsync<PgDaySheetRow>(
            """
            SELECT s.account_no AS "AccountNo", m.member_no AS "MemberNo", m.name_en AS "MemberName", m.name_kn AS "MemberNameKn", c.amount AS "Amount",
                   c.mode AS "Mode", c.entered_at AS "EnteredAt", v.voucher_no AS "VoucherNo"
              FROM pg_collection c
              JOIN sub_account s ON s.id = c.sub_account_id
              JOIN pg_account p ON p.sub_account_id = c.sub_account_id
              JOIN member m ON m.id = p.member_id
              JOIN voucher v ON v.id = c.voucher_id
             WHERE c.agent_id = @agentId AND c.collected_on = @day
               AND NOT EXISTS (SELECT 1 FROM voucher r WHERE r.reverses_voucher_id = c.voucher_id)
             ORDER BY c.entered_at, s.account_no
            """, new { agentId, day })).ToList();
        return new PgDaySheet(agent.Id, agent.Name, agent.Area, day, rows, rows.Sum(r => r.Amount));
    }

    // ---------------- Reading an account ----------------

    private sealed record Row(long SubAccountId, string AccountNo, short BranchId, string Status, long MemberId, string MemberNo, string MemberName,
        string? MemberNameKn, string? Phone, string SchemeCode, string SchemeNameEn, string SchemeNameKn, decimal DailyAmount, int Months, decimal Rate,
        DateOnly OpenedOn, DateOnly MaturityDate, decimal Balance, int AgentId, string AgentName, DateOnly? ClosedOn, string? ClosureType,
        decimal InterestPaid, decimal Deduction, long? CloseVoucherId, string? CloseVoucherNo, int PrematureMinMonths, decimal PrematureDeduction,
        decimal PrematureRateCut, int CommissionRecoveryMonths);

    private const string Select =
        """
        SELECT p.sub_account_id AS "SubAccountId", s.account_no AS "AccountNo", s.branch_id AS "BranchId", p.status AS "Status", m.id AS "MemberId",
               m.member_no AS "MemberNo", m.name_en AS "MemberName", m.name_kn AS "MemberNameKn", m.phone AS "Phone", p.scheme_code AS "SchemeCode",
               sc.name_en AS "SchemeNameEn", sc.name_kn AS "SchemeNameKn", p.daily_amount AS "DailyAmount", p.months AS "Months", p.rate AS "Rate",
               p.opened_on AS "OpenedOn", p.maturity_date AS "MaturityDate", coalesce(ab.balance, 0) AS "Balance", p.agent_id AS "AgentId",
               u.full_name AS "AgentName", p.closed_on AS "ClosedOn", p.closure_type AS "ClosureType", p.interest_paid AS "InterestPaid",
               p.deduction AS "Deduction", p.close_voucher_id AS "CloseVoucherId", cv.voucher_no AS "CloseVoucherNo",
               sc.premature_min_months AS "PrematureMinMonths", sc.premature_deduction AS "PrematureDeduction", sc.premature_rate_cut AS "PrematureRateCut",
               sc.commission_recovery_months AS "CommissionRecoveryMonths"
          FROM pg_account p
          JOIN sub_account s ON s.id = p.sub_account_id
          JOIN member m ON m.id = p.member_id
          JOIN pg_scheme sc ON sc.code = p.scheme_code
          JOIN pg_agent a ON a.id = p.agent_id
          JOIN app_user u ON u.id = a.user_id
          LEFT JOIN account_balance ab ON ab.sub_account_id = s.id
          LEFT JOIN voucher cv ON cv.id = p.close_voucher_id
        """;

    private static async Task<List<(DateOnly On, decimal Amount)>> CollectedAsync(NpgsqlConnection conn, NpgsqlTransaction? tx, long subId) =>
        (await conn.QueryAsync<(DateOnly On, decimal Amount)>(
            """
            SELECT c.collected_on, c.amount FROM pg_collection c
             WHERE c.sub_account_id = @subId AND NOT EXISTS (SELECT 1 FROM voucher r WHERE r.reverses_voucher_id = c.voucher_id)
             ORDER BY c.collected_on, c.id
            """, new { subId }, tx)).ToList();

    private static async Task<decimal> SavingsRateAsync(NpgsqlConnection conn, NpgsqlTransaction? tx, DateOnly day) =>
        await conn.ExecuteScalarAsync<decimal?>(
            """
            SELECT r.rate FROM product_rate r JOIN product p ON p.id = r.product_id
             WHERE p.kind = 'SAVINGS' AND r.effective_from <= @day ORDER BY r.effective_from DESC LIMIT 1
            """, new { day }, tx) ?? 0;

    private static async Task<PgClosureQuote> ClosureAsync(NpgsqlConnection conn, NpgsqlTransaction? tx, RequestContext ctx, Row r,
        List<(DateOnly On, decimal Amount)> collected, DateOnly day)
    {
        var deposited = r.Balance;
        var held = PigmyMath.MonthsHeld(r.OpenedOn, day);
        if (day >= r.MaturityDate)
        {
            var interest = PigmyMath.Interest(collected, day, r.MaturityDate, r.Rate, await SavingsRateAsync(conn, tx, day));
            return new PgClosureQuote("MATURITY", day, held, deposited, r.Rate, "CONTRACT", interest, 0, deposited + interest, null);
        }
        var blocker = ctx.Can("pigmy.manage") ? null : "early closure needs the manager";
        if (held < r.PrematureMinMonths)
        {
            var deduction = PigmyMath.Round(deposited * r.PrematureDeduction / 100m);
            return new PgClosureQuote("PREMATURE", day, held, deposited, 0, "TOO_EARLY", 0, deduction, deposited - deduction, blocker);
        }
        var rate = Math.Max(0, r.Rate - r.PrematureRateCut);
        var early = PigmyMath.Interest(collected, day, r.MaturityDate, rate);
        return new PgClosureQuote("PREMATURE", day, held, deposited, rate, "RATE_LESS_CUT", early, 0, deposited + early, blocker);
    }

    public static async Task<PgView> GetAsync(NpgsqlConnection conn, RequestContext ctx, string accountNo)
    {
        ctx.Require("member.view");
        var r = await conn.QuerySingleOrDefaultAsync<Row>(Select + " WHERE s.account_no = @accountNo", new { accountNo })
                ?? throw DomainException.NotFound("Pigmy account");
        var day = await DayAsync(conn, null, ctx.BranchId);
        var collected = await CollectedAsync(conn, null, r.SubAccountId);
        var list = (await conn.QueryAsync<PgCollection>(
            """
            SELECT c.id AS "Id", c.collected_on AS "CollectedOn", c.amount AS "Amount", c.mode AS "Mode", au.full_name AS "AgentName",
                   c.voucher_id AS "VoucherId", v.voucher_no AS "VoucherNo", eu.full_name AS "EnteredBy", c.entered_at AS "EnteredAt",
                   EXISTS (SELECT 1 FROM voucher r WHERE r.reverses_voucher_id = c.voucher_id) AS "Reversed"
              FROM pg_collection c
              JOIN voucher v ON v.id = c.voucher_id
              JOIN pg_agent a ON a.id = c.agent_id
              JOIN app_user au ON au.id = a.user_id
              JOIN app_user eu ON eu.id = c.entered_by
             WHERE c.sub_account_id = @s
             ORDER BY c.collected_on DESC, c.id DESC
            """, new { s = r.SubAccountId })).ToList();
        var closure = r.Status == "ACTIVE" ? await ClosureAsync(conn, null, ctx, r, collected, day) : null;
        var soFar = r.Status == "ACTIVE" ? PigmyMath.Interest(collected, day, r.MaturityDate, r.Rate) : 0;
        return new PgView(r.AccountNo, r.Status, r.MemberId, r.MemberNo, r.MemberName, r.MemberNameKn, r.Phone, r.SchemeCode, r.SchemeNameEn,
            r.SchemeNameKn, r.DailyAmount, r.Months, r.Rate, r.OpenedOn, r.MaturityDate, r.Balance, r.AgentId, r.AgentName,
            collected.Select(c => c.On).Distinct().Count(), collected.Count > 0 ? collected.Max(c => c.On) : null, soFar,
            r.ClosedOn, r.ClosureType, r.InterestPaid, r.Deduction, r.CloseVoucherId, r.CloseVoucherNo, closure, list, day);
    }

    // ---------------- Closing ----------------

    private static async Task<(string Gl, string AccountNo)?> SavingsOfAsync(NpgsqlConnection conn, NpgsqlTransaction tx, long memberId) =>
        await conn.QuerySingleOrDefaultAsync<(string, string)?>(
            """
            SELECT s.control_gl_code, s.account_no FROM sub_account s JOIN product p ON p.id = s.product_id
             WHERE s.member_id = @memberId AND p.kind = 'SAVINGS' AND s.status = 'ACTIVE' ORDER BY s.id LIMIT 1
            """, new { memberId }, tx);

    public static async Task<PgCloseResult> CloseAsync(NpgsqlConnection conn, RequestContext ctx, string accountNo, PgCloseInput req)
    {
        ctx.Require("txn.post");
        if (string.IsNullOrWhiteSpace(req.IdempotencyKey)) throw new DomainException("VALIDATION", "idempotencyKey is required");
        return await conn.InTransactionAsync(async tx =>
        {
            var replay = await conn.QuerySingleOrDefaultAsync<(long Id, string No)>("SELECT id, voucher_no FROM voucher WHERE idempotency_key = @k", new { k = req.IdempotencyKey }, tx);
            if (replay.No is not null) return new PgCloseResult(replay.Id, replay.No, 0);
            var day = await LedgerService.OpenDayAsync(conn, tx, ctx.BranchId);
            var r = await conn.QuerySingleOrDefaultAsync<Row>(Select + " WHERE s.account_no = @accountNo FOR UPDATE OF p", new { accountNo }, tx)
                    ?? throw DomainException.NotFound("Pigmy account");
            if (r.BranchId != ctx.BranchId) throw new DomainException("OTHER_BRANCH_ACCOUNT", "This pigmy account belongs to another branch");
            if (r.Status != "ACTIVE") throw DomainException.Conflict("PIGMY_CLOSED", "This pigmy account is already closed");
            var q = await ClosureAsync(conn, tx, ctx, r, await CollectedAsync(conn, tx, r.SubAccountId), day);
            if (q.Blocker is not null) throw DomainException.Forbidden(q.Blocker);
            if (q.Payable <= 0 && r.Balance <= 0)
            {
                // Nothing was ever collected: close without a voucher
                await conn.ExecuteAsync("UPDATE pg_account SET status = 'CLOSED', closed_on = @day, closure_type = @t WHERE sub_account_id = @id", new { day, t = q.Type, id = r.SubAccountId }, tx);
                await conn.ExecuteAsync("UPDATE sub_account SET status = 'CLOSED', closed_on = @day WHERE id = @id", new { day, id = r.SubAccountId }, tx);
                await Audit.WriteAsync(conn, tx, ctx, "PIGMY_CLOSED", "sub_account", r.AccountNo, new { type = q.Type, payable = 0 });
                return new PgCloseResult(0, "", 0);
            }
            var lines = new List<PostingLine> { PostingLine.Dr(PgGl, r.Balance, r.AccountNo) };
            if (q.Interest > 0) lines.Add(PostingLine.Dr(InterestGl, q.Interest));
            if (q.Deduction > 0) lines.Add(PostingLine.Cr(DeductionGl, q.Deduction));
            if (req.To is not ("CASH" or "SB")) throw new DomainException("VALIDATION", "pay out in cash or to the member's savings account");
            // A loan against this pigmy is paid from the proceeds first; the member gets the rest
            var payable = q.Payable;
            var settle = await DepositLoanService.SettleFromDepositAsync(conn, tx, r.SubAccountId, day, payable);
            if (settle is not null) { lines.AddRange(settle.Lines); payable -= settle.Total; }
            if (payable > 0 && req.To == "CASH") lines.Add(PostingLine.Cr(CashGl, payable, await LedgerService.DrawerAsync(conn, tx, ctx.UserId, ctx.BranchId)));
            else if (payable > 0)
            {
                var sb = await SavingsOfAsync(conn, tx, r.MemberId) ?? throw new DomainException("VALIDATION", "the member has no active savings account");
                lines.Add(PostingLine.Cr(sb.Gl, payable, sb.AccountNo));
            }
            var voucher = await LedgerService.PostAsync(conn, tx, ctx.BranchId, day, req.To == "CASH" && payable > 0 ? VoucherTypes.Payment : VoucherTypes.Transfer,
                "PG_CLOSE", $"Pigmy {r.AccountNo} closed ({(q.Type == "MATURITY" ? "matured" : "early")}): ₹{r.Balance:0.00}, interest ₹{q.Interest:0.00}, deduction ₹{q.Deduction:0.00}",
                req.IdempotencyKey, ctx.UserId, lines);
            await conn.ExecuteAsync(
                """
                UPDATE pg_account SET status = 'CLOSED', closed_on = @day, closure_type = @type, interest_paid = @interest, deduction = @deduction, close_voucher_id = @v
                 WHERE sub_account_id = @id
                """, new { day, type = q.Type, interest = q.Interest, deduction = q.Deduction, v = voucher.Id, id = r.SubAccountId }, tx);
            await conn.ExecuteAsync("UPDATE sub_account SET status = 'CLOSED', closed_on = @day WHERE id = @id", new { day, id = r.SubAccountId }, tx);
            if (settle is not null) await DepositLoanService.SettledAsync(conn, tx, ctx, settle, day, voucher.Id, voucher.VoucherNo);
            var recovered = await RecoverCommissionAsync(conn, tx, r, q, day);
            await Audit.WriteAsync(conn, tx, ctx, "PIGMY_CLOSED", "voucher", voucher.VoucherNo,
                new { AccountNo = r.AccountNo, type = q.Type, deposited = r.Balance, interest = q.Interest, deduction = q.Deduction, payable, to = req.To,
                      loanSettled = settle?.Total, commissionRecovered = recovered });
            return new PgCloseResult(voucher.Id, voucher.VoucherNo, payable);
        });
    }

    /// <summary>
    /// An account closed early, within the scheme's recovery months: the commission each agent earned on its
    /// collections is taken back from that agent's next commission.
    /// </summary>
    private static async Task<decimal> RecoverCommissionAsync(NpgsqlConnection conn, NpgsqlTransaction tx, Row r, PgClosureQuote q, DateOnly day)
    {
        if (q.Type != "PREMATURE" || q.MonthsHeld >= r.CommissionRecoveryMonths) return 0;
        var perAgent = (await conn.QueryAsync<(int AgentId, decimal Collected, decimal Pct)>(
            """
            SELECT c.agent_id, sum(c.amount), a.commission_pct
              FROM pg_collection c JOIN pg_agent a ON a.id = c.agent_id
             WHERE c.sub_account_id = @s AND NOT EXISTS (SELECT 1 FROM voucher x WHERE x.reverses_voucher_id = c.voucher_id)
             GROUP BY c.agent_id, a.commission_pct
            """, new { s = r.SubAccountId }, tx)).ToList();
        decimal total = 0;
        foreach (var (agentId, collected, pct) in perAgent)
        {
            var amount = PigmyMath.Round(collected * pct / 100m);
            if (amount <= 0) continue;
            await conn.ExecuteAsync(
                """
                INSERT INTO pg_commission_recovery (agent_id, sub_account_id, collected, pct, amount, created_on, note)
                VALUES (@agentId, @s, @collected, @pct, @amount, @day, @note)
                """, new { agentId, s = r.SubAccountId, collected, pct, amount, day, note = $"{r.AccountNo} closed after {q.MonthsHeld} months" }, tx);
            total += amount;
        }
        return total;
    }

    // ---------------- Moving accounts to another agent ----------------

    /// <summary>Moves an agent's running accounts (all, or the ones named) to another agent of the branch.</summary>
    public static async Task<PgMoveResult> MoveAccountsAsync(NpgsqlConnection conn, RequestContext ctx, int fromAgentId, PgMoveInput req)
    {
        ctx.Require("pigmy.manage");
        if (req.ToAgentId == fromAgentId) throw new DomainException("VALIDATION", "choose a different agent");
        return await conn.InTransactionAsync(async tx =>
        {
            var agents = (await conn.QueryAsync<(int Id, bool Active, string Name)>(
                "SELECT a.id, a.is_active, u.full_name FROM pg_agent a JOIN app_user u ON u.id = a.user_id WHERE a.id IN (@f, @t) AND a.branch_id = @b",
                new { f = fromAgentId, t = req.ToAgentId, b = ctx.BranchId }, tx)).ToDictionary(a => a.Id);
            if (!agents.ContainsKey(fromAgentId) || !agents.TryGetValue(req.ToAgentId, out var to)) throw DomainException.NotFound("Agent");
            if (!to.Active) throw new DomainException("VALIDATION", "the new agent is not collecting");
            var nos = req.AccountNos is { Count: > 0 } ? req.AccountNos.ToArray() : null;
            var moved = await conn.ExecuteAsync(
                """
                UPDATE pg_account p SET agent_id = @t
                  FROM sub_account s
                 WHERE s.id = p.sub_account_id AND p.agent_id = @f AND p.status = 'ACTIVE' AND (@nos::text[] IS NULL OR s.account_no = ANY(@nos))
                """, new { f = fromAgentId, t = req.ToAgentId, nos }, tx);
            if (moved == 0) throw new DomainException("NOTHING_TO_MOVE", "This agent has no running accounts to move");
            await Audit.WriteAsync(conn, tx, ctx, "PIGMY_ACCOUNTS_MOVED", "pg_agent", fromAgentId.ToString(),
                new { from = agents[fromAgentId].Name, to = to.Name, accounts = moved, only = nos });
            return new PgMoveResult(moved, to.Name);
        });
    }

    // ---------------- Collection summary (report) ----------------

    public static async Task<PgSummary> SummaryAsync(NpgsqlConnection conn, RequestContext ctx, DateOnly from, DateOnly to, bool allBranches)
    {
        ctx.Require("report.view");
        if (allBranches && ctx.Role is not ("ADMIN" or "MANAGER" or "AUDITOR")) throw DomainException.Forbidden("Only managers and auditors can see all branches together");
        if (to < from) throw new DomainException("BAD_PERIOD", "The period ends before it starts");
        var p = new { all = allBranches, b = ctx.BranchId, from, to };
        const string live = "NOT EXISTS (SELECT 1 FROM voucher x WHERE x.reverses_voucher_id = c.voucher_id)";
        var agents = (await conn.QueryAsync<PgSummaryRow>(
            $"""
            SELECT a.id AS "AgentId", u.full_name AS "AgentName", a.area AS "Area", br.code AS "BranchCode",
                   coalesce(col.days, 0) AS "DaysWorked", coalesce(col.n, 0) AS "Collections", coalesce(col.accounts, 0) AS "Accounts",
                   coalesce(col.amount, 0) AS "Collected",
                   coalesce(h.counted, 0) AS "HandedOver", coalesce(h.short, 0) AS "Short", coalesce(h.excess, 0) AS "Excess",
                   coalesce(ab.balance, 0) AS "HeldNow"
              FROM pg_agent a
              JOIN app_user u ON u.id = a.user_id
              JOIN branch br ON br.id = a.branch_id
              LEFT JOIN account_balance ab ON ab.sub_account_id = a.sub_account_id
              LEFT JOIN LATERAL (
                  SELECT count(DISTINCT c.collected_on)::int AS days, count(*)::int AS n, count(DISTINCT c.sub_account_id)::int AS accounts, sum(c.amount) AS amount
                    FROM pg_collection c WHERE c.agent_id = a.id AND c.collected_on BETWEEN @from AND @to AND {live}) col ON true
              LEFT JOIN LATERAL (
                  SELECT sum(x.counted) AS counted, sum(greatest(x.held - x.counted, 0)) AS short, sum(greatest(x.counted - x.held, 0)) AS excess
                    FROM pg_handover x WHERE x.agent_id = a.id AND x.business_date BETWEEN @from AND @to) h ON true
             WHERE (@all OR a.branch_id = @b)
             ORDER BY br.code, u.full_name
            """, p)).Where(r => r.Collections > 0 || r.HandedOver > 0 || r.HeldNow != 0).ToList();
        var days = (await conn.QueryAsync<PgSummaryDay>(
            $"""
            SELECT c.collected_on AS "Day", count(*)::int AS "Collections", sum(c.amount) AS "Collected"
              FROM pg_collection c JOIN pg_agent a ON a.id = c.agent_id
             WHERE (@all OR a.branch_id = @b) AND c.collected_on BETWEEN @from AND @to AND {live}
             GROUP BY c.collected_on ORDER BY c.collected_on
            """, p)).ToList();
        return new PgSummary(from, to, allBranches, agents, days,
            agents.Sum(a => a.Collected), agents.Sum(a => a.HandedOver), agents.Sum(a => a.Short), agents.Sum(a => a.Excess), agents.Sum(a => a.HeldNow));
    }

    // ---------------- Register ----------------

    public static async Task<PgListResult> ListAsync(NpgsqlConnection conn, RequestContext ctx, PgListQuery query)
    {
        ctx.Require("member.view");
        var day = await DayAsync(conn, null, ctx.BranchId);
        var all = (await conn.QueryAsync<PgListItem>(
            """
            SELECT s.account_no AS "AccountNo", m.id AS "MemberId", m.member_no AS "MemberNo", m.name_en AS "MemberName", m.name_kn AS "MemberNameKn",
                   p.scheme_code AS "SchemeCode", p.agent_id AS "AgentId", u.full_name AS "AgentName", p.daily_amount AS "DailyAmount",
                   p.opened_on AS "OpenedOn", p.maturity_date AS "MaturityDate", coalesce(ab.balance, 0) AS "Balance",
                   lc.last AS "LastCollectedOn", (@day - coalesce(lc.last, p.opened_on))::int AS "DaysSinceCollection",
                   p.status AS "Status", p.closed_on AS "ClosedOn"
              FROM pg_account p
              JOIN sub_account s ON s.id = p.sub_account_id
              JOIN member m ON m.id = p.member_id
              JOIN pg_agent a ON a.id = p.agent_id
              JOIN app_user u ON u.id = a.user_id
              LEFT JOIN account_balance ab ON ab.sub_account_id = s.id
              LEFT JOIN LATERAL (SELECT max(c.collected_on) AS last FROM pg_collection c WHERE c.sub_account_id = p.sub_account_id) lc ON true
             WHERE s.branch_id = @b
             ORDER BY s.account_no
            """, new { b = ctx.BranchId, day })).ToList();
        bool Active(PgListItem i) => i.Status == "ACTIVE";
        bool Matured(PgListItem i) => Active(i) && day >= i.MaturityDate;
        bool Idle(PgListItem i) => Active(i) && !Matured(i) && i.DaysSinceCollection >= IdleDays;
        var view = (query.View ?? "ACTIVE").ToUpperInvariant();
        var q = query.Q?.Trim();
        var shown = all.Where(i => view switch
            {
                "IDLE" => Idle(i),
                "MATURED" => Matured(i),
                "CLOSED" => i.Status == "CLOSED",
                "ALL" => true,
                _ => Active(i),
            })
            .Where(i => query.AgentId is null || i.AgentId == query.AgentId)
            .Where(i => string.IsNullOrEmpty(q) || i.AccountNo.Contains(q, StringComparison.OrdinalIgnoreCase) || i.MemberNo.Contains(q, StringComparison.OrdinalIgnoreCase)
                        || i.MemberName.Contains(q, StringComparison.OrdinalIgnoreCase) || (i.MemberNameKn ?? "").Contains(q))
            .OrderByDescending(i => view == "IDLE" ? i.DaysSinceCollection : 0).ThenBy(i => view == "MATURED" ? i.MaturityDate.DayNumber : 0).ThenBy(i => i.AccountNo)
            .ToList();
        return new PgListResult(shown, shown.Count, shown.Sum(i => i.Balance), day, all.Count(Active), all.Count(Idle), all.Count(Matured), all.Count(i => i.Status == "CLOSED"));
    }

    // ---------------- Agent hands cash to a cashier ----------------

    public static async Task<PgHandoverResult> HandoverAsync(NpgsqlConnection conn, RequestContext ctx, int agentId, PgHandoverInput req)
    {
        ctx.Require("cash.handle");
        if (string.IsNullOrWhiteSpace(req.IdempotencyKey)) throw new DomainException("VALIDATION", "idempotencyKey is required");
        if (req.Counted < 0 || decimal.Round(req.Counted, 2) != req.Counted) throw new DomainException("INVALID_AMOUNT", "enter the cash counted");
        return await conn.InTransactionAsync(async tx =>
        {
            var replay = await conn.QuerySingleOrDefaultAsync<(long Id, string No)>("SELECT id, voucher_no FROM voucher WHERE idempotency_key = @k", new { k = req.IdempotencyKey }, tx);
            if (replay.No is not null) return new PgHandoverResult(replay.Id, replay.No, 0, req.Counted, 0, 0);
            var day = await LedgerService.OpenDayAsync(conn, tx, ctx.BranchId);
            var agent = await conn.QuerySingleOrDefaultAsync<(int Id, long SubId, string AccountNo, string Name)>(
                """
                SELECT a.id, s.id, s.account_no, u.full_name FROM pg_agent a JOIN sub_account s ON s.id = a.sub_account_id JOIN app_user u ON u.id = a.user_id
                 WHERE a.id = @agentId AND a.branch_id = @b FOR UPDATE OF a
                """, new { agentId, b = ctx.BranchId }, tx);
            if (agent.AccountNo is null) throw DomainException.NotFound("Agent");
            var held = await conn.ExecuteScalarAsync<decimal>("SELECT coalesce(balance, 0) FROM account_balance WHERE sub_account_id = @s", new { s = agent.SubId }, tx);
            if (held <= 0) throw DomainException.Conflict("NOTHING_TO_HAND_OVER", "This agent holds no cash");
            var shortBy = Math.Max(0, held - req.Counted);
            var excess = Math.Max(0, req.Counted - held);
            if ((shortBy > 0 || excess > 0) && string.IsNullOrWhiteSpace(req.Remarks))
                throw new DomainException("REMARKS_REQUIRED", "The cash does not match: write what happened");
            var drawer = await LedgerService.DrawerAsync(conn, tx, ctx.UserId, ctx.BranchId);
            var lines = new List<PostingLine>();
            if (req.Counted > 0) lines.Add(PostingLine.Dr(CashGl, req.Counted, drawer));
            if (shortBy > 0) lines.Add(PostingLine.Dr(ShortGl, shortBy));
            lines.Add(PostingLine.Cr(AgentCashGl, held, agent.AccountNo));
            if (excess > 0) lines.Add(PostingLine.Cr(ExcessGl, excess));
            var v = await LedgerService.PostAsync(conn, tx, ctx.BranchId, day, VoucherTypes.Contra, "PG_HANDOVER",
                $"Pigmy cash from {agent.Name}: held ₹{held:0.00}, counted ₹{req.Counted:0.00}"
                + (shortBy > 0 ? $"; short by {shortBy:0.00}" : excess > 0 ? $"; excess {excess:0.00}" : "")
                + (string.IsNullOrWhiteSpace(req.Remarks) ? "" : $" ({req.Remarks.Trim()})"),
                req.IdempotencyKey, ctx.UserId, lines);
            await conn.ExecuteAsync(
                "INSERT INTO pg_handover (agent_id, business_date, held, counted, remarks, voucher_id, received_by) VALUES (@a, @day, @held, @counted, @remarks, @v, @u)",
                new { a = agent.Id, day, held, counted = req.Counted, remarks = req.Remarks?.Trim(), v = v.Id, u = ctx.UserId }, tx);
            await Audit.WriteAsync(conn, tx, ctx, "PIGMY_HANDOVER", "voucher", v.VoucherNo, new { agent = agent.Name, held, counted = req.Counted, shortBy, excess });
            return new PgHandoverResult(v.Id, v.VoucherNo, held, req.Counted, shortBy, excess);
        });
    }

    // ---------------- Commission ----------------

    private static DateOnly MonthStart(DateOnly d) => new(d.Year, d.Month, 1);

    public static async Task<PgCommissionMonth> CommissionAsync(NpgsqlConnection conn, RequestContext ctx, DateOnly month)
    {
        ctx.Require("member.view");
        month = MonthStart(month);
        var rows = (await conn.QueryAsync<PgCommissionRow>(
            """
            SELECT a.id AS "AgentId", u.full_name AS "AgentName", @month AS "Month",
                   coalesce(pc.collected, col.collected, 0) AS "Collected", coalesce(pc.pct, a.commission_pct) AS "Pct",
                   coalesce(pc.gross, round(coalesce(col.collected, 0) * a.commission_pct / 100, 2)) AS "Gross",
                   coalesce(pc.recovered, (SELECT coalesce(sum(r.amount), 0) FROM pg_commission_recovery r
                                            WHERE r.agent_id = a.id AND r.commission_id IS NULL AND r.created_on < @next)) AS "Recovery",
                   coalesce(pc.amount, 0) AS "Amount",
                   pc.id AS "Id", v.voucher_no AS "VoucherNo", pc.paid_on AS "PaidOn", pc.paid_via AS "PaidVia", pv.voucher_no AS "PaidVoucherNo",
                   a.member_id IS NOT NULL AS "CanPayToSavings"
              FROM pg_agent a
              JOIN app_user u ON u.id = a.user_id
              LEFT JOIN pg_commission pc ON pc.agent_id = a.id AND pc.month = @month
              LEFT JOIN voucher v ON v.id = pc.voucher_id
              LEFT JOIN voucher pv ON pv.id = pc.paid_voucher_id
              LEFT JOIN LATERAL (
                  SELECT sum(c.amount) AS collected FROM pg_collection c
                   WHERE c.agent_id = a.id AND c.collected_on >= @month AND c.collected_on < @next
                     AND NOT EXISTS (SELECT 1 FROM voucher r WHERE r.reverses_voucher_id = c.voucher_id)) col ON true
             WHERE a.branch_id = @b AND (a.is_active OR pc.id IS NOT NULL OR col.collected > 0)
             ORDER BY u.full_name
            """, new { b = ctx.BranchId, month, next = month.AddMonths(1) }))
            // Not booked yet: what is paid never goes below zero, anything still owed carries to the next month
            .Select(r => r.Id is not null ? r : r with { Recovery = Math.Min(r.Recovery, r.Gross), Amount = Math.Max(0, r.Gross - r.Recovery) })
            .ToList();
        return new PgCommissionMonth(month, rows.Any(r => r.Id is not null), rows, rows.Sum(r => r.Amount));
    }

    /// <summary>Books the month's commission for every agent: the expense, owed to each agent until paid.</summary>
    public static async Task<PgCommissionMonth> PostCommissionAsync(NpgsqlConnection conn, RequestContext ctx, DateOnly month)
    {
        ctx.Require("pigmy.manage");
        month = MonthStart(month);
        await conn.InTransactionAsync(async tx =>
        {
            var day = await LedgerService.OpenDayAsync(conn, tx, ctx.BranchId);
            if (month.AddMonths(1) > day) throw new DomainException("MONTH_NOT_OVER", "Work out commission once the month is over");
            if (await conn.ExecuteScalarAsync<bool>(
                    "SELECT EXISTS (SELECT 1 FROM pg_commission pc JOIN pg_agent a ON a.id = pc.agent_id WHERE pc.month = @month AND a.branch_id = @b)",
                    new { month, b = ctx.BranchId }, tx))
                throw DomainException.Conflict("COMMISSION_POSTED", "Commission for this month is already booked");
            var preview = await CommissionAsync(conn, ctx, month);
            foreach (var r in preview.Rows.Where(r => r.Gross > 0 || r.Recovery > 0))
            {
                long? vid = null;
                if (r.Amount > 0)
                {
                    var v = await LedgerService.PostAsync(conn, tx, ctx.BranchId, day, VoucherTypes.Transfer, "PG_COMMISSION",
                        $"Pigmy commission {month:MMM yyyy}: {r.AgentName}, {r.Pct:0.##}% of ₹{r.Collected:0.00}"
                        + (r.Recovery > 0 ? $", less ₹{r.Recovery:0.00} for accounts closed early" : ""),
                        $"pg-commission-{ctx.BranchId}-{r.AgentId}-{month:yyyyMM}", ctx.UserId,
                        [PostingLine.Dr(CommissionGl, r.Amount), PostingLine.Cr(PayableGl, r.Amount)]);
                    vid = v.Id;
                }
                var cid = await conn.ExecuteScalarAsync<long>(
                    """
                    INSERT INTO pg_commission (agent_id, month, collected, pct, gross, recovered, amount, voucher_id)
                    VALUES (@a, @month, @c, @p, @g, @rec, @amt, @v) RETURNING id
                    """, new { a = r.AgentId, month, c = r.Collected, p = r.Pct, g = r.Gross, rec = r.Recovery, amt = r.Amount, v = vid }, tx);
                // The recoveries are taken from this commission; any part it could not cover is carried forward
                var next = month.AddMonths(1);
                var owed = await conn.ExecuteScalarAsync<decimal>(
                    "SELECT coalesce(sum(amount), 0) FROM pg_commission_recovery WHERE agent_id = @a AND commission_id IS NULL AND created_on < @next",
                    new { a = r.AgentId, next }, tx);
                if (owed <= 0) continue;
                await conn.ExecuteAsync(
                    "UPDATE pg_commission_recovery SET commission_id = @cid WHERE agent_id = @a AND commission_id IS NULL AND created_on < @next",
                    new { cid, a = r.AgentId, next }, tx);
                if (owed > r.Recovery)
                    await conn.ExecuteAsync(
                        "INSERT INTO pg_commission_recovery (agent_id, collected, pct, amount, created_on, note) VALUES (@a, 0, 0, @rest, @next, @note)",
                        new { a = r.AgentId, rest = owed - r.Recovery, next, note = $"Carried from {month:MMM yyyy}" }, tx);
            }

            await Audit.WriteAsync(conn, tx, ctx, "PIGMY_COMMISSION_BOOKED", "month", month.ToString("yyyy-MM"),
                new { agents = preview.Rows.Count(r => r.Amount > 0), total = preview.Total, recovered = preview.Rows.Sum(r => r.Recovery) });
            return 0;
        });
        return await CommissionAsync(conn, ctx, month);
    }

    public static async Task<PgCommissionRow> PayCommissionAsync(NpgsqlConnection conn, RequestContext ctx, long id, PgCommissionPayInput req)
    {
        ctx.Require("txn.post");
        if (string.IsNullOrWhiteSpace(req.IdempotencyKey)) throw new DomainException("VALIDATION", "idempotencyKey is required");
        var month = await conn.InTransactionAsync(async tx =>
        {
            var c = await conn.QuerySingleOrDefaultAsync<(long Id, int AgentId, DateOnly Month, decimal Amount, DateOnly? PaidOn, long? MemberId, string Name)>(
                """
                SELECT pc.id, pc.agent_id, pc.month, pc.amount, pc.paid_on, a.member_id, u.full_name
                  FROM pg_commission pc JOIN pg_agent a ON a.id = pc.agent_id JOIN app_user u ON u.id = a.user_id
                 WHERE pc.id = @id AND a.branch_id = @b FOR UPDATE OF pc
                """, new { id, b = ctx.BranchId }, tx);
            if (c.Name is null) throw DomainException.NotFound("Commission");
            if (c.PaidOn is not null) throw DomainException.Conflict("COMMISSION_PAID", "This commission is already paid");
            if (c.Amount <= 0) throw DomainException.Conflict("NOTHING_TO_PAY", "There is no commission to pay");
            var day = await LedgerService.OpenDayAsync(conn, tx, ctx.BranchId);
            PostingLine credit;
            if (req.Via == "CASH") credit = PostingLine.Cr(CashGl, c.Amount, await LedgerService.DrawerAsync(conn, tx, ctx.UserId, ctx.BranchId));
            else if (req.Via == "SB")
            {
                if (c.MemberId is null) throw new DomainException("VALIDATION", "this agent has no savings account with the sangha; pay in cash");
                var sb = await SavingsOfAsync(conn, tx, c.MemberId.Value) ?? throw new DomainException("VALIDATION", "the agent's savings account is not active");
                credit = PostingLine.Cr(sb.Gl, c.Amount, sb.AccountNo);
            }
            else throw new DomainException("VALIDATION", "pay in cash or to the agent's savings account");
            var v = await LedgerService.PostAsync(conn, tx, ctx.BranchId, day, req.Via == "CASH" ? VoucherTypes.Payment : VoucherTypes.Transfer, "PG_COMMISSION_PAID",
                $"Pigmy commission {c.Month:MMM yyyy} paid to {c.Name}", req.IdempotencyKey, ctx.UserId, [PostingLine.Dr(PayableGl, c.Amount), credit]);
            await conn.ExecuteAsync("UPDATE pg_commission SET paid_voucher_id = @v, paid_on = @day, paid_via = @via WHERE id = @id",
                new { v = v.Id, day, via = req.Via, id }, tx);
            await Audit.WriteAsync(conn, tx, ctx, "PIGMY_COMMISSION_PAID", "voucher", v.VoucherNo, new { agent = c.Name, amount = c.Amount, via = req.Via });
            return c.Month;
        });
        return (await CommissionAsync(conn, ctx, month)).Rows.First(r => r.Id == id);
    }
}

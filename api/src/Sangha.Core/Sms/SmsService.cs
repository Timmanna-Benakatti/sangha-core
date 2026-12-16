using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Dapper;
using Npgsql;
using Sangha.Core.Common;
using Sangha.Core.Data;
using Sangha.Core.Ledger;
using Sangha.Core.Loans;
using Sangha.Core.Deposits;

namespace Sangha.Core.Sms;

public sealed record SmsSettings(string Mode, DateTimeOffset? ActiveSince, string? EntityId, string? Header, string? OfficePhone, string? ShortNameEn,
    string? ShortNameKn, string? GatewayUrl, bool HasGatewayKey, string ReminderTime, int LoanDueDays, int RdDueDays, int FdDays, int OverdueAfterDays,
    int OverdueEveryDays, DateOnly? RemindersOn, IReadOnlyList<string> Problems);

/// <summary>GatewayKey: null keeps the stored key, "" removes it.</summary>
public sealed record SmsSettingsInput(string Mode, string? EntityId, string? Header, string? OfficePhone, string? ShortNameEn, string? ShortNameKn,
    string? GatewayUrl, string? GatewayKey, string ReminderTime, int LoanDueDays, int RdDueDays, int FdDays, int OverdueAfterDays, int OverdueEveryDays);

/// <summary>ToRegister is the exact text to enter on the DLT portal; Sample is how a member sees it.</summary>
public sealed record SmsTemplate(string Code, string Lang, string Body, IReadOnlyList<string> VarNames, string? DltTemplateId, bool IsActive,
    bool MemberCanStop, short Sort, string ToRegister, string Sample, int Parts, int Length);
public sealed record SmsTemplateInput(string? DltTemplateId, bool IsActive);

public sealed record SmsMessage(long Id, long? MemberId, string? MemberNo, string? MemberName, string? Mobile, string Code, string Lang, string Text,
    string Status, string? Reason, long? VoucherId, string? VoucherNo, DateTimeOffset CreatedAt, DateTimeOffset? SentAt, int Attempts, string? GatewayReply, bool IsTest);
public sealed record SmsMessageList(IReadOnlyList<SmsMessage> Items, int Count, int Recorded, int Queued, int Sent, int Failed, int Skipped);

public sealed record SmsMemberPrefs(long MemberId, string? Mobile, bool MobileOk, string Lang, IReadOnlyList<string> Stopped,
    IReadOnlyList<SmsMemberChoice> Choices, IReadOnlyList<SmsMessage> Recent);
public sealed record SmsMemberChoice(string Code, bool MemberCanStop, bool On);
public sealed record SmsMemberPrefsInput(string Lang, IReadOnlyList<string> Stopped);

public sealed record SmsTestInput(string Mobile, string Code, string Lang);
public sealed record SmsRunResult(int Made, int Reminders, int Sent, int Failed);

/// <summary>A message ready to go out through the SMS company.</summary>
public sealed record SmsOutgoing(long Id, string Mobile, string Text, string? DltTemplateId, int Attempts);

/// <summary>Pure rules for the wording: easy to test, no database.</summary>
public static class SmsText
{
    private static readonly Regex Tag = new(@"\{#(numeric|number|alphanumeric)#\}", RegexOptions.Compiled);
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>The text registered on DLT: the fixed parts from the settings filled in, the variable tags kept.</summary>
    public static string ToRegister(string body, string? office, string? sangha) =>
        body.Replace("{office}", string.IsNullOrWhiteSpace(office) ? "[office number]" : office.Trim())
            .Replace("{sangha}", string.IsNullOrWhiteSpace(sangha) ? "[sangha name]" : sangha.Trim());

    /// <summary>The message a member receives. Each variable tag is filled, in order, from the named values.</summary>
    public static string Render(string body, IReadOnlyList<string> varNames, IReadOnlyDictionary<string, string> values, string? office, string? sangha)
    {
        var i = 0;
        return Tag.Replace(ToRegister(body, office, sangha), m =>
        {
            var name = i < varNames.Count ? varNames[i] : "";
            i++;
            var v = values.TryGetValue(name, out var x) ? x : "";
            return m.Groups[1].Value == "alphanumeric" ? Alnum(v) : Digits(v);
        });
    }

    public static int VariableCount(string body) => Tag.Matches(body).Count;

    /// <summary>A numeric variable carries digits only, so amounts are whole rupees.</summary>
    public static string Rupees(decimal amount) => Math.Round(Math.Abs(amount), 0, MidpointRounding.AwayFromZero).ToString("0", Inv);

    /// <summary>Only the last 4 digits of an account number go out by SMS.</summary>
    public static string Last4(string accountNo)
    {
        var digits = new string(accountNo.Where(char.IsAsciiDigit).ToArray());
        return digits.Length >= 4 ? digits[^4..] : digits.PadLeft(4, '0');
    }

    /// <summary>05Jan2027: letters and digits only, as an alphanumeric variable must be.</summary>
    public static string Day(DateOnly d) => d.ToString("ddMMMyyyy", Inv);

    /// <summary>A 10-digit Indian mobile number, or null.</summary>
    public static string? Mobile(string? phone)
    {
        var d = new string((phone ?? "").Where(char.IsAsciiDigit).ToArray());
        // A leading 0 is not stripped: 0 + 10 digits is as likely an STD landline (08350 123456) as a mobile
        if (d.Length == 12 && d.StartsWith("91", StringComparison.Ordinal)) d = d[2..];
        return d.Length == 10 && d[0] is >= '6' and <= '9' ? d : null;
    }

    /// <summary>Parts the message is billed as: 160/153 letters in English, 70/67 when it has Kannada.</summary>
    public static int Parts(string text)
    {
        var unicode = text.Any(c => c > 127);
        var n = text.Length;
        return unicode ? (n <= 70 ? 1 : (n + 66) / 67) : (n <= 160 ? 1 : (n + 152) / 153);
    }

    private static string Digits(string v) => new(v.Where(char.IsAsciiDigit).ToArray());
    private static string Alnum(string v)
    {
        var s = new string(v.Where(char.IsAsciiLetterOrDigit).ToArray());
        return s.Length > 40 ? s[..40] : s;
    }

    public static readonly IReadOnlyDictionary<string, string> Sample = new Dictionary<string, string>
    {
        ["amount"] = "500", ["account"] = "0001", ["balance"] = "12500", ["date"] = "05Jan2027",
    };
}

public static class SmsService
{
    public static readonly string[] Codes =
        ["SAVINGS_CREDIT", "SAVINGS_DEBIT", "PIGMY_COLLECT", "LOAN_PAYMENT", "LOAN_DUE", "LOAN_OVERDUE", "LOAN_PAID_OUT", "RD_DUE", "FD_MATURITY", "GOLD_RETURNED"];
    private static readonly string[] RepayEvents = ["LN_REPAY", "LN_CLOSE", "GL_REPAY", "GL_CLOSE", "DL_REPAY", "DL_CLOSE"];
    private static readonly string[] DisburseEvents = ["LN_DISBURSE", "GL_DISBURSE", "DL_DISBURSE"];
    private static readonly TimeZoneInfo India = TimeZoneInfo.FindSystemTimeZoneById("Asia/Kolkata");

    public static DateOnly TodayInIndia(DateTimeOffset now) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, India).DateTime);
    private static TimeOnly NowInIndia(DateTimeOffset now) => TimeOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, India).DateTime);

    // ---------------- Settings ----------------

    private sealed record SettingsRow(string Mode, DateTime? ActiveSince, string? EntityId, string? Header, string? OfficePhone, string? ShortNameEn,
        string? ShortNameKn, string? GatewayUrl, string? GatewayKey, TimeOnly ReminderTime, int LoanDueDays, int RdDueDays, int FdDays,
        int OverdueAfterDays, int OverdueEveryDays, long ComposedUpto, DateOnly? RemindersOn);

    private const string SettingsSelect = """
        SELECT mode AS "Mode", active_since AS "ActiveSince", entity_id AS "EntityId", header AS "Header", office_phone AS "OfficePhone",
               short_name_en AS "ShortNameEn", short_name_kn AS "ShortNameKn", gateway_url AS "GatewayUrl", gateway_key AS "GatewayKey",
               reminder_time AS "ReminderTime", loan_due_days AS "LoanDueDays", rd_due_days AS "RdDueDays", fd_days AS "FdDays",
               overdue_after_days AS "OverdueAfterDays", overdue_every_days AS "OverdueEveryDays", composed_upto AS "ComposedUpto",
               reminders_on AS "RemindersOn"
          FROM sms_settings WHERE id = 1
        """;

    private static Task<SettingsRow> RowAsync(NpgsqlConnection conn, NpgsqlTransaction? tx = null, bool forUpdate = false) =>
        conn.QuerySingleAsync<SettingsRow>(SettingsSelect + (forUpdate ? " FOR UPDATE" : ""), transaction: tx);

    /// <summary>What still stops messages from being sent: shown on the settings page; sending is refused while any remain.</summary>
    private static List<string> ProblemsOf(SettingsRow s, IReadOnlyList<SmsTemplate> templates)
    {
        var p = new List<string>();
        if (string.IsNullOrWhiteSpace(s.EntityId)) p.Add("DLT entity ID is not entered");
        if (string.IsNullOrWhiteSpace(s.Header)) p.Add("Sender name (header) is not entered");
        if (string.IsNullOrWhiteSpace(s.OfficePhone)) p.Add("Office phone number is not entered");
        if (string.IsNullOrWhiteSpace(s.ShortNameEn) || string.IsNullOrWhiteSpace(s.ShortNameKn)) p.Add("Sangha's short name is not entered in both languages");
        if (string.IsNullOrWhiteSpace(s.GatewayUrl)) p.Add("SMS company's send address is not entered");
        var missing = templates.Where(t => t.IsActive && string.IsNullOrWhiteSpace(t.DltTemplateId)).Select(t => $"{t.Code} ({t.Lang})").ToList();
        if (missing.Count > 0) p.Add($"DLT template ID missing for {string.Join(", ", missing)}");
        return p;
    }

    private static SmsSettings View(SettingsRow s, IReadOnlyList<SmsTemplate> templates) =>
        new(s.Mode, s.ActiveSince is { } a ? new DateTimeOffset(DateTime.SpecifyKind(a, DateTimeKind.Utc)) : null, s.EntityId, s.Header, s.OfficePhone,
            s.ShortNameEn, s.ShortNameKn, s.GatewayUrl, !string.IsNullOrEmpty(s.GatewayKey), s.ReminderTime.ToString("HH:mm", CultureInfo.InvariantCulture),
            s.LoanDueDays, s.RdDueDays, s.FdDays, s.OverdueAfterDays, s.OverdueEveryDays, s.RemindersOn,
            ProblemsOf(s, templates));

    public static async Task<SmsSettings> SettingsAsync(NpgsqlConnection conn, RequestContext ctx)
    {
        ctx.Require("settings.edit");
        var s = await RowAsync(conn);
        return View(s, await TemplatesOfAsync(conn, null, s));
    }

    public static async Task<SmsSettings> SaveSettingsAsync(NpgsqlConnection conn, RequestContext ctx, SmsSettingsInput req)
    {
        ctx.Require("settings.edit");
        var mode = (req.Mode ?? "").ToUpperInvariant();
        if (mode is not ("OFF" or "RECORD" or "SEND")) throw new DomainException("VALIDATION", "choose Off, Record only or Send");
        var header = req.Header?.Trim().ToUpperInvariant();
        if (!string.IsNullOrEmpty(header) && !Regex.IsMatch(header, "^[A-Z]{6}$")) throw new DomainException("VALIDATION", "the sender name is 6 letters, for example SDGSAI");
        var office = req.OfficePhone?.Trim();
        if (!string.IsNullOrEmpty(office) && !Regex.IsMatch(office, @"^\d{10,11}$")) throw new DomainException("VALIDATION", "enter the office number as 10 or 11 digits, no spaces");
        if (!TimeOnly.TryParseExact(req.ReminderTime, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var at) || at < new TimeOnly(8, 0) || at > new TimeOnly(19, 0))
            throw new DomainException("VALIDATION", "reminders go out between 08:00 and 19:00");
        var url = req.GatewayUrl?.Trim();
        if (!string.IsNullOrEmpty(url) && (!Uri.TryCreate(url.Replace("{", "").Replace("}", ""), UriKind.Absolute, out var u) || u.Scheme != "https" || !url.Contains("{text}") || !url.Contains("{mobile")))
            throw new DomainException("VALIDATION", "the send address must start with https:// and contain {mobile} and {text}");
        return await conn.InTransactionAsync(async tx =>
        {
            var before = await RowAsync(conn, tx, forUpdate: true);
            var key = req.GatewayKey is null ? before.GatewayKey : req.GatewayKey.Trim() == "" ? null : req.GatewayKey.Trim();
            await conn.ExecuteAsync(
                """
                UPDATE sms_settings SET mode = @mode, entity_id = @EntityId, header = @header, office_phone = @office, short_name_en = @ShortNameEn,
                       short_name_kn = @ShortNameKn, gateway_url = @url, gateway_key = @key, reminder_time = @at, loan_due_days = @LoanDueDays,
                       rd_due_days = @RdDueDays, fd_days = @FdDays, overdue_after_days = @OverdueAfterDays, overdue_every_days = @OverdueEveryDays,
                       active_since = CASE WHEN @mode <> 'OFF' AND (mode = 'OFF' OR active_since IS NULL) THEN now() ELSE active_since END,
                       composed_upto = CASE WHEN @mode <> 'OFF' AND mode = 'OFF' THEN (SELECT coalesce(max(id), 0) FROM voucher) ELSE composed_upto END,
                       updated_at = now(), updated_by = @u
                 WHERE id = 1
                """, new
                {
                    mode, EntityId = Blank(req.EntityId), header = Blank(header), office = Blank(office), ShortNameEn = Blank(req.ShortNameEn),
                    ShortNameKn = Blank(req.ShortNameKn), url = Blank(url), key, at, req.LoanDueDays, req.RdDueDays, req.FdDays,
                    req.OverdueAfterDays, req.OverdueEveryDays, u = ctx.UserId,
                }, tx);
            var after = await RowAsync(conn, tx);
            var templates = await TemplatesOfAsync(conn, tx, after);
            if (mode == "SEND" && ProblemsOf(after, templates) is { Count: > 0 } problems)
                throw new DomainException("NOT_READY", "Messages cannot be sent yet: " + string.Join("; ", problems));
            await Audit.WriteAsync(conn, tx, ctx, "SMS_SETTINGS_CHANGED", "sms_settings", "1", new
            {
                mode = new { before = before.Mode, after = mode }, header, office, keyChanged = req.GatewayKey is not null, url,
            });
            return View(after, templates);
        });
    }

    private static string? Blank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    // ---------------- Templates ----------------

    private sealed record TemplateRow(string Code, string Lang, string Body, string VarList, string? DltTemplateId, bool IsActive, bool MemberCanStop, short Sort);

    private static async Task<List<SmsTemplate>> TemplatesOfAsync(NpgsqlConnection conn, NpgsqlTransaction? tx, SettingsRow s) =>
        (await conn.QueryAsync<TemplateRow>(
            """
            SELECT code AS "Code", lang AS "Lang", body AS "Body", array_to_string(var_names, ',') AS "VarList", dlt_template_id AS "DltTemplateId",
                   is_active AS "IsActive", member_can_stop AS "MemberCanStop", sort AS "Sort"
              FROM sms_template ORDER BY sort, lang
            """, transaction: tx))
        .Select(t =>
        {
            var varNames = t.VarList.Split(',', StringSplitOptions.RemoveEmptyEntries);
            var sangha = t.Lang == "kn" ? s.ShortNameKn : s.ShortNameEn;
            var sample = SmsText.Render(t.Body, varNames, SmsText.Sample, s.OfficePhone, sangha);
            return new SmsTemplate(t.Code, t.Lang, t.Body, varNames, t.DltTemplateId, t.IsActive, t.MemberCanStop, t.Sort,
                SmsText.ToRegister(t.Body, s.OfficePhone, sangha), sample, SmsText.Parts(sample), sample.Length);
        }).ToList();

    public static async Task<IReadOnlyList<SmsTemplate>> TemplatesAsync(NpgsqlConnection conn, RequestContext ctx)
    {
        ctx.Require("settings.edit");
        return await TemplatesOfAsync(conn, null, await RowAsync(conn));
    }

    /// <summary>Only the DLT template ID and on/off change here: the wording itself is what was registered.</summary>
    public static async Task<SmsTemplate> SaveTemplateAsync(NpgsqlConnection conn, RequestContext ctx, string code, string lang, SmsTemplateInput req)
    {
        ctx.Require("settings.edit");
        var id = req.DltTemplateId?.Trim();
        if (!string.IsNullOrEmpty(id) && !Regex.IsMatch(id, @"^\d{10,25}$")) throw new DomainException("VALIDATION", "a DLT template ID is digits only");
        return await conn.InTransactionAsync(async tx =>
        {
            var n = await conn.ExecuteAsync("UPDATE sms_template SET dlt_template_id = @id, is_active = @a WHERE code = @code AND lang = @lang",
                new { id = Blank(id), a = req.IsActive, code, lang }, tx);
            if (n == 0) throw DomainException.NotFound("Message");
            await Audit.WriteAsync(conn, tx, ctx, "SMS_TEMPLATE_CHANGED", "sms_template", $"{code}/{lang}", new { dltTemplateId = id, req.IsActive });
            return (await TemplatesOfAsync(conn, tx, await RowAsync(conn, tx))).Single(t => t.Code == code && t.Lang == lang);
        });
    }

    // ---------------- Making messages ----------------

    private sealed record Draft(short? BranchId, long MemberId, string Code, Dictionary<string, string> Vars, long? VoucherId, string RefKey);
    private sealed record MemberRow(long Id, string? Phone, string SmsLang, string StoppedList)
    {
        public string[] SmsStopped => StoppedList.Split(',', StringSplitOptions.RemoveEmptyEntries);
    }

    /// <summary>Writes drafts into the outbox, each once. Returns how many were new.</summary>
    private static async Task<int> SaveDraftsAsync(NpgsqlConnection conn, SettingsRow s, List<Draft> drafts)
    {
        if (drafts.Count == 0) return 0;
        var templates = (await TemplatesOfAsync(conn, null, s)).ToDictionary(t => (t.Code, t.Lang));
        var members = (await conn.QueryAsync<MemberRow>(
            "SELECT id AS \"Id\", phone AS \"Phone\", sms_lang AS \"SmsLang\", array_to_string(sms_stopped, ',') AS \"StoppedList\" FROM member WHERE id = ANY(@ids)",
            new { ids = drafts.Select(d => d.MemberId).Distinct().ToArray() })).ToDictionary(m => m.Id);
        var made = 0;
        foreach (var d in drafts)
        {
            if (!members.TryGetValue(d.MemberId, out var m)) continue;
            if (!templates.TryGetValue((d.Code, m.SmsLang), out var t) || !t.IsActive) continue;
            var mobile = SmsText.Mobile(m.Phone);
            var text = SmsText.Render(t.Body, t.VarNames, d.Vars, s.OfficePhone, m.SmsLang == "kn" ? s.ShortNameKn : s.ShortNameEn);
            var (status, reason) =
                mobile is null ? ("SKIPPED", "No valid mobile number for the member")
                : t.MemberCanStop && m.SmsStopped.Contains(d.Code) ? ("SKIPPED", "The member asked not to get this message")
                : s.Mode == "RECORD" ? ("RECORDED", "Recorded only: sending is not switched on")
                : string.IsNullOrWhiteSpace(t.DltTemplateId) ? ("SKIPPED", "No DLT template ID for this message")
                : ("QUEUED", (string?)null);
            made += await conn.ExecuteAsync(
                """
                INSERT INTO sms_message (branch_id, member_id, mobile, code, lang, vars, text, dlt_template_id, status, reason, voucher_id, ref_key)
                VALUES (@b, @m, @mobile, @code, @lang, @vars::jsonb, @text, @tid, @status, @reason, @v, @key)
                ON CONFLICT (ref_key) DO NOTHING
                """, new
                {
                    b = d.BranchId, m = d.MemberId, mobile, code = d.Code, lang = m.SmsLang, vars = JsonSerializer.Serialize(d.Vars), text,
                    tid = t.DltTemplateId, status, reason, v = d.VoucherId, key = d.RefKey,
                });
        }
        return made;
    }

    private sealed record LineRow(long VoucherId, short BranchId, string EventCode, long SubAccountId, string Kind, string AccountNo, long MemberId,
        decimal Net, decimal After, decimal Income);

    /// <summary>Turns vouchers posted since the last run into member messages.</summary>
    public static async Task<int> ComposeAsync(NpgsqlConnection conn, DateTimeOffset now)
    {
        var s = await RowAsync(conn);
        if (s.Mode == "OFF" || s.ActiveSince is null) return 0;
        // Look back a little in case a slower posting committed after a later one; each message is made once anyway
        var rows = (await conn.QueryAsync<LineRow>(
            """
            WITH lines AS (
                SELECT v.id AS voucher_id, v.branch_id, v.event_code, s.id AS sub_id, p.kind, s.account_no, s.member_id, p.control_gl_code,
                       sum(CASE WHEN l.gl_code = p.control_gl_code THEN l.credit - l.debit ELSE 0 END) AS net
                  FROM voucher v
                  JOIN voucher_line l ON l.voucher_id = v.id
                  JOIN sub_account s ON s.id = l.sub_account_id
                  JOIN product p ON p.id = s.product_id
                 WHERE v.id > @from AND v.posted_at >= @since AND v.posted_at < @upto AND v.reverses_voucher_id IS NULL
                   AND s.owner_type = 'MEMBER' AND s.member_id IS NOT NULL AND p.kind IN ('SAVINGS', 'PIGMY', 'LOAN')
                 GROUP BY v.id, v.branch_id, v.event_code, s.id, p.kind, s.account_no, s.member_id, p.control_gl_code
            )
            SELECT x.voucher_id AS "VoucherId", x.branch_id AS "BranchId", x.event_code AS "EventCode", x.sub_id AS "SubAccountId", x.kind AS "Kind",
                   x.account_no AS "AccountNo", x.member_id AS "MemberId", x.net AS "Net",
                   (SELECT coalesce(sum(b.credit - b.debit), 0) FROM voucher_line b
                     WHERE b.sub_account_id = x.sub_id AND b.gl_code = x.control_gl_code AND b.voucher_id <= x.voucher_id) AS "After",
                   (SELECT coalesce(sum(i.credit - i.debit), 0) FROM voucher_line i
                     WHERE i.voucher_id = x.voucher_id AND i.gl_code LIKE '4%' AND i.sub_account_id IS NULL) AS "Income"
              FROM lines x WHERE x.net <> 0
             ORDER BY x.voucher_id
            """, new
            {
                from = Math.Max(0, s.ComposedUpto - 500),
                since = s.ActiveSince.Value,
                upto = now.UtcDateTime.AddSeconds(-2),
            })).ToList();

        var drafts = new List<Draft>();
        foreach (var r in rows)
        {
            Dictionary<string, string> V(decimal amount, decimal? balance = null, DateOnly? date = null)
            {
                var v = new Dictionary<string, string> { ["amount"] = SmsText.Rupees(amount), ["account"] = SmsText.Last4(r.AccountNo) };
                if (balance is { } b) v["balance"] = SmsText.Rupees(b);
                if (date is { } d) v["date"] = SmsText.Day(d);
                return v;
            }
            string Key(string code) => $"v:{r.VoucherId}:{r.SubAccountId}:{code}";
            switch (r.Kind)
            {
                case "SAVINGS":
                    var code = r.Net > 0 ? "SAVINGS_CREDIT" : "SAVINGS_DEBIT";
                    drafts.Add(new Draft(r.BranchId, r.MemberId, code, V(r.Net, r.After), r.VoucherId, Key(code)));
                    break;
                case "PIGMY" when r.EventCode == "PG_COLLECT" && r.Net > 0:
                    drafts.Add(new Draft(r.BranchId, r.MemberId, "PIGMY_COLLECT", V(r.Net, r.After), r.VoucherId, Key("PIGMY_COLLECT")));
                    break;
                case "LOAN" when RepayEvents.Contains(r.EventCode) && r.Net > 0:
                    // What the member paid: principal plus the interest and penal taken with it
                    drafts.Add(new Draft(r.BranchId, r.MemberId, "LOAN_PAYMENT", V(r.Net + Math.Max(0, r.Income), -r.After), r.VoucherId, Key("LOAN_PAYMENT")));
                    break;
                case "LOAN" when DisburseEvents.Contains(r.EventCode) && r.Net < 0:
                    var due = await conn.QuerySingleOrDefaultAsync<DateOnly?>(
                        """
                        SELECT coalesce((SELECT first_due FROM ln_loan WHERE sub_account_id = @s), (SELECT due_date FROM gold_loan WHERE sub_account_id = @s),
                                        (SELECT due_date FROM dl_loan WHERE sub_account_id = @s))
                        """, new { s = r.SubAccountId });
                    if (due is { } dd)
                        drafts.Add(new Draft(r.BranchId, r.MemberId, "LOAN_PAID_OUT", V(-r.Net, null, dd), r.VoucherId, Key("LOAN_PAID_OUT")));
                    break;
            }
        }
        // Interest-only payments on member loans: no line on the loan account, found through the loan's voucher link
        var interestOnly = await conn.QueryAsync<(long VoucherId, short BranchId, long SubId, string AccountNo, long MemberId, decimal Paid, decimal After)>(
            """
            SELECT v.id, v.branch_id, s.id, s.account_no, s.member_id,
                   (SELECT coalesce(sum(i.credit - i.debit), 0) FROM voucher_line i WHERE i.voucher_id = v.id AND i.gl_code LIKE '4%'),
                   (SELECT coalesce(sum(b.credit - b.debit), 0) FROM voucher_line b WHERE b.sub_account_id = s.id AND b.voucher_id <= v.id)
              FROM ln_voucher x
              JOIN voucher v ON v.id = x.voucher_id
              JOIN ln_loan l ON l.id = x.loan_id
              JOIN sub_account s ON s.id = l.sub_account_id
             WHERE v.id > @from AND v.posted_at >= @since AND v.posted_at < @upto AND v.reverses_voucher_id IS NULL
               AND v.event_code IN ('LN_REPAY', 'LN_CLOSE')
               AND NOT EXISTS (SELECT 1 FROM voucher_line z WHERE z.voucher_id = v.id AND z.sub_account_id = s.id)
            """, new { from = Math.Max(0, s.ComposedUpto - 500), since = s.ActiveSince.Value, upto = now.UtcDateTime.AddSeconds(-2) });
        foreach (var r in interestOnly.Where(r => r.Paid > 0))
            drafts.Add(new Draft(r.BranchId, r.MemberId, "LOAN_PAYMENT",
                new Dictionary<string, string> { ["amount"] = SmsText.Rupees(r.Paid), ["account"] = SmsText.Last4(r.AccountNo), ["balance"] = SmsText.Rupees(-r.After) },
                r.VoucherId, $"v:{r.VoucherId}:{r.SubId}:LOAN_PAYMENT"));

        // Gold handed back
        var released = await conn.QueryAsync<(long Id, short BranchId, long MemberId, string AccountNo)>(
            """
            SELECT g.id, g.branch_id, g.member_id, s.account_no
              FROM gold_loan g JOIN sub_account s ON s.id = g.sub_account_id
             WHERE g.released_at IS NOT NULL AND g.released_at >= @since AND g.released_at > now() - interval '2 days'
            """, new { since = s.ActiveSince.Value });
        foreach (var g in released)
            drafts.Add(new Draft(g.BranchId, g.MemberId, "GOLD_RETURNED", new Dictionary<string, string> { ["account"] = SmsText.Last4(g.AccountNo) },
                null, $"gold:{g.Id}:returned"));

        var made = await SaveDraftsAsync(conn, s, drafts);
        var upto = rows.Count > 0 ? rows.Max(r => r.VoucherId) : s.ComposedUpto;
        if (upto > s.ComposedUpto) await conn.ExecuteAsync("UPDATE sms_settings SET composed_upto = @upto WHERE id = 1 AND composed_upto < @upto", new { upto });
        return made;
    }

    /// <summary>Once a day, at the reminder time: dues, overdue loans, RD instalments and FD maturities.</summary>
    public static async Task<int> RemindAsync(NpgsqlConnection conn, DateTimeOffset now, bool force = false)
    {
        var s = await RowAsync(conn);
        if (s.Mode == "OFF") return 0;
        var today = TodayInIndia(now);
        if (!force && (NowInIndia(now) < s.ReminderTime || (s.RemindersOn is { } r && r >= today))) return 0;
        var drafts = new List<Draft>();
        bool Overdue(int days) => days >= s.OverdueAfterDays && (days - s.OverdueAfterDays) % s.OverdueEveryDays == 0;
        Dictionary<string, string> V(string accountNo, decimal amount, DateOnly? date = null)
        {
            var v = new Dictionary<string, string> { ["account"] = SmsText.Last4(accountNo), ["amount"] = SmsText.Rupees(amount) };
            if (date is { } d) v["date"] = SmsText.Day(d);
            return v;
        }

        foreach (var l in await TermLoanService.RemindersAsync(conn, today))
        {
            if (l.NextDueOn is { } due && due == today.AddDays(s.LoanDueDays) && l.NextEmi > 0)
                drafts.Add(new Draft(l.BranchId, l.MemberId, "LOAN_DUE", V(l.AccountNo, l.NextEmi, due), null, $"ln:{l.LoanId}:due:{due:yyyy-MM-dd}"));
            if (l.DueNow > 0 && Overdue(l.DaysOverdue))
                drafts.Add(new Draft(l.BranchId, l.MemberId, "LOAN_OVERDUE", V(l.AccountNo, l.DueNow), null, $"ln:{l.LoanId}:overdue:{today:yyyy-MM-dd}"));
        }
        // Gold loans and loans against deposits fall due once, on their due date
        var single = await conn.QueryAsync<(string Kind, long Id, short BranchId, long MemberId, string AccountNo, DateOnly Due, decimal Outstanding)>(
            """
            SELECT 'gold', g.id, g.branch_id, g.member_id, s.account_no, g.due_date, g.outstanding
              FROM gold_loan g JOIN sub_account s ON s.id = g.sub_account_id WHERE g.status = 'ACTIVE' AND g.due_date IS NOT NULL
            UNION ALL
            SELECT 'dl', d.id, d.branch_id, d.member_id, s.account_no, d.due_date, d.outstanding
              FROM dl_loan d JOIN sub_account s ON s.id = d.sub_account_id WHERE d.status = 'ACTIVE'
            """);
        foreach (var x in single.Where(x => x.Outstanding > 0))
        {
            var due = x.Due;
            if (due == today.AddDays(s.LoanDueDays))
                drafts.Add(new Draft(x.BranchId, x.MemberId, "LOAN_DUE", V(x.AccountNo, x.Outstanding, due), null, $"{x.Kind}:{x.Id}:due:{due:yyyy-MM-dd}"));
            var late = today.DayNumber - due.DayNumber;
            if (late > 0 && Overdue(late))
                drafts.Add(new Draft(x.BranchId, x.MemberId, "LOAN_OVERDUE", V(x.AccountNo, x.Outstanding), null, $"{x.Kind}:{x.Id}:overdue:{today:yyyy-MM-dd}"));
        }
        var rds = await conn.QueryAsync<(long SubId, short BranchId, long MemberId, string AccountNo, DateOnly OpenedOn, int Paid, int Months, decimal Instalment)>(
            """
            SELECT r.sub_account_id, s.branch_id, s.member_id, s.account_no, r.opened_on, r.instalments_paid, r.months, r.instalment
              FROM rd_account r JOIN sub_account s ON s.id = r.sub_account_id WHERE r.status = 'ACTIVE' AND r.instalments_paid < r.months
            """);
        foreach (var x in rds)
        {
            var due = RdMath.DueOn(x.OpenedOn, x.Paid + 1);
            if (due == today.AddDays(s.RdDueDays))
                drafts.Add(new Draft(x.BranchId, x.MemberId, "RD_DUE", V(x.AccountNo, x.Instalment, due), null, $"rd:{x.SubId}:due:{due:yyyy-MM-dd}"));
        }
        var fds = await conn.QueryAsync<(long SubId, short BranchId, long MemberId, string AccountNo, DateOnly Maturity, decimal Amount)>(
            """
            SELECT f.sub_account_id, s.branch_id, s.member_id, s.account_no, f.maturity_date, f.maturity_amount
              FROM fd_account f JOIN sub_account s ON s.id = f.sub_account_id WHERE f.status = 'ACTIVE' AND f.maturity_date = @d
            """, new { d = today.AddDays(s.FdDays) });
        foreach (var x in fds)
            drafts.Add(new Draft(x.BranchId, x.MemberId, "FD_MATURITY", V(x.AccountNo, x.Amount, x.Maturity), null,
                $"fd:{x.SubId}:maturity:{x.Maturity:yyyy-MM-dd}"));

        var made = await SaveDraftsAsync(conn, s, drafts);
        await conn.ExecuteAsync("UPDATE sms_settings SET reminders_on = @today WHERE id = 1", new { today });
        return made;
    }

    // ---------------- Sending (the gateway itself lives in the API) ----------------

    public sealed record GatewayConfig(string Url, string? Key, string? Header, string? EntityId);

    public static async Task<(GatewayConfig? Gateway, IReadOnlyList<SmsOutgoing> Batch)> TakeBatchAsync(NpgsqlConnection conn, int max = 50)
    {
        var s = await RowAsync(conn);
        if (s.Mode != "SEND" || string.IsNullOrWhiteSpace(s.GatewayUrl)) return (null, []);
        var batch = (await conn.QueryAsync<SmsOutgoing>(
            """
            SELECT id AS "Id", mobile AS "Mobile", text AS "Text", dlt_template_id AS "DltTemplateId", attempts AS "Attempts"
              FROM sms_message WHERE status = 'QUEUED' AND send_after <= now() ORDER BY id LIMIT @max
            """, new { max })).ToList();
        return (new GatewayConfig(s.GatewayUrl, s.GatewayKey, s.Header, s.EntityId), batch);
    }

    public static Task MarkSentAsync(NpgsqlConnection conn, long id, string? reply) =>
        conn.ExecuteAsync("UPDATE sms_message SET status = 'SENT', sent_at = now(), attempts = attempts + 1, gateway_reply = @r, reason = NULL WHERE id = @id",
            new { id, r = Cut(reply) });

    /// <summary>Tried again after 5 and 10 minutes; after the third failure it stays failed for someone to look at.</summary>
    public static Task MarkFailedAsync(NpgsqlConnection conn, long id, int attempts, string reason) =>
        conn.ExecuteAsync(
            """
            UPDATE sms_message SET attempts = attempts + 1, reason = @reason, gateway_reply = @reason,
                   status = CASE WHEN attempts + 1 >= 3 THEN 'FAILED' ELSE 'QUEUED' END,
                   send_after = now() + make_interval(mins => 5 * (attempts + 1))
             WHERE id = @id
            """, new { id, reason = Cut(reason) });

    private static string? Cut(string? s) => s is null ? null : s.Length > 300 ? s[..300] : s;

    // ---------------- Outbox ----------------

    private const string MessageSelect = """
        SELECT x.id AS "Id", x.member_id AS "MemberId", m.member_no AS "MemberNo", m.name_en AS "MemberName", x.mobile AS "Mobile", x.code AS "Code",
               x.lang AS "Lang", x.text AS "Text", x.status AS "Status", x.reason AS "Reason", x.voucher_id AS "VoucherId", v.voucher_no AS "VoucherNo",
               x.created_at AS "CreatedAt", x.sent_at AS "SentAt", x.attempts AS "Attempts", x.gateway_reply AS "GatewayReply", x.is_test AS "IsTest"
          FROM sms_message x
          LEFT JOIN member m ON m.id = x.member_id
          LEFT JOIN voucher v ON v.id = x.voucher_id
        """;

    private sealed record MessageRow(long Id, long? MemberId, string? MemberNo, string? MemberName, string? Mobile, string Code, string Lang, string Text,
        string Status, string? Reason, long? VoucherId, string? VoucherNo, DateTime CreatedAt, DateTime? SentAt, int Attempts, string? GatewayReply, bool IsTest);

    private static SmsMessage Map(MessageRow r) => new(r.Id, r.MemberId, r.MemberNo, r.MemberName, r.Mobile, r.Code, r.Lang, r.Text, r.Status, r.Reason,
        r.VoucherId, r.VoucherNo, new DateTimeOffset(DateTime.SpecifyKind(r.CreatedAt, DateTimeKind.Utc)),
        r.SentAt is { } t ? new DateTimeOffset(DateTime.SpecifyKind(t, DateTimeKind.Utc)) : null, r.Attempts, r.GatewayReply, r.IsTest);

    public static async Task<SmsMessageList> MessagesAsync(NpgsqlConnection conn, RequestContext ctx, DateOnly from, DateOnly to, string? status, string? q, bool allBranches)
    {
        ctx.Require("report.view");
        if (allBranches && ctx.Role is not ("ADMIN" or "MANAGER" or "AUDITOR")) throw DomainException.Forbidden("Only managers and auditors can see all branches together");
        var p = new { from = from.ToDateTime(TimeOnly.MinValue), to = to.AddDays(1).ToDateTime(TimeOnly.MinValue), all = allBranches, b = ctx.BranchId };
        const string where = """
             WHERE x.created_at >= @from::timestamp AT TIME ZONE 'Asia/Kolkata' AND x.created_at < @to::timestamp AT TIME ZONE 'Asia/Kolkata'
               AND (@all OR x.branch_id = @b OR x.branch_id IS NULL)
            """;
        var counts = await conn.QuerySingleAsync<(int Recorded, int Queued, int Sent, int Failed, int Skipped)>(
            $"""
            SELECT count(*) FILTER (WHERE status = 'RECORDED')::int, count(*) FILTER (WHERE status = 'QUEUED')::int, count(*) FILTER (WHERE status = 'SENT')::int,
                   count(*) FILTER (WHERE status = 'FAILED')::int, count(*) FILTER (WHERE status = 'SKIPPED')::int
              FROM sms_message x {where}
            """, p);
        var term = q?.Trim();
        var rows = (await conn.QueryAsync<MessageRow>(
            MessageSelect + where + """
               AND (@status::text IS NULL OR x.status = @status)
               AND (@q::text IS NULL OR x.mobile LIKE '%' || @q || '%' OR m.member_no ILIKE @q || '%' OR m.name_en ILIKE '%' || @q || '%')
             ORDER BY x.id DESC LIMIT 500
            """, new { p.from, p.to, p.all, p.b, status = string.IsNullOrWhiteSpace(status) ? null : status.ToUpperInvariant(), q = string.IsNullOrEmpty(term) ? null : term }))
            .Select(Map).ToList();
        return new SmsMessageList(rows, rows.Count, counts.Recorded, counts.Queued, counts.Sent, counts.Failed, counts.Skipped);
    }

    public static async Task<SmsMessage> RetryAsync(NpgsqlConnection conn, RequestContext ctx, long id)
    {
        ctx.Require("settings.edit");
        var s = await RowAsync(conn);
        if (s.Mode != "SEND") throw new DomainException("NOT_SENDING", "Switch sending on first");
        var n = await conn.ExecuteAsync(
            "UPDATE sms_message SET status = 'QUEUED', attempts = 0, send_after = now(), reason = NULL WHERE id = @id AND status = 'FAILED'", new { id });
        if (n == 0) throw DomainException.Conflict("NOT_FAILED", "Only a failed message can be sent again");
        await Audit.WriteAsync(conn, null, ctx, "SMS_RETRIED", "sms_message", id.ToString(CultureInfo.InvariantCulture));
        return Map(await conn.QuerySingleAsync<MessageRow>(MessageSelect + " WHERE x.id = @id", new { id }));
    }

    /// <summary>A sample message to a phone the admin gives: checks the wording and the SMS company before members get anything.</summary>
    public static async Task<SmsMessage> TestAsync(NpgsqlConnection conn, RequestContext ctx, SmsTestInput req)
    {
        ctx.Require("settings.edit");
        var mobile = SmsText.Mobile(req.Mobile) ?? throw new DomainException("VALIDATION", "enter a 10-digit mobile number");
        var s = await RowAsync(conn);
        if (s.Mode == "OFF") throw new DomainException("NOT_SENDING", "Switch messages on (Record only or Send) first");
        var t = (await TemplatesOfAsync(conn, null, s)).SingleOrDefault(x => x.Code == req.Code && x.Lang == req.Lang) ?? throw DomainException.NotFound("Message");
        var queued = s.Mode == "SEND" && !string.IsNullOrWhiteSpace(t.DltTemplateId);
        var id = await conn.ExecuteScalarAsync<long>(
            """
            INSERT INTO sms_message (branch_id, mobile, code, lang, vars, text, dlt_template_id, status, reason, ref_key, is_test)
            VALUES (@b, @mobile, @code, @lang, '{}'::jsonb, @text, @tid, @status, @reason, @key, true) RETURNING id
            """, new
            {
                b = ctx.BranchId, mobile, code = t.Code, lang = t.Lang, text = t.Sample, tid = t.DltTemplateId,
                status = queued ? "QUEUED" : "RECORDED",
                reason = queued ? null : s.Mode == "SEND" ? "No DLT template ID for this message" : "Recorded only: sending is not switched on",
                key = $"test:{Guid.NewGuid():N}",
            });
        await Audit.WriteAsync(conn, null, ctx, "SMS_TEST", "sms_message", id.ToString(CultureInfo.InvariantCulture), new { mobile, req.Code, req.Lang });
        return Map(await conn.QuerySingleAsync<MessageRow>(MessageSelect + " WHERE x.id = @id", new { id }));
    }

    // ---------------- Member's choices ----------------

    public static async Task<SmsMemberPrefs> MemberAsync(NpgsqlConnection conn, RequestContext ctx, long memberId)
    {
        ctx.Require("member.view");
        var m = await conn.QuerySingleOrDefaultAsync<MemberRow>(
            "SELECT id AS \"Id\", phone AS \"Phone\", sms_lang AS \"SmsLang\", array_to_string(sms_stopped, ',') AS \"StoppedList\" FROM member WHERE id = @memberId", new { memberId })
            ?? throw DomainException.NotFound("Member");
        var canStop = (await conn.QueryAsync<(string Code, bool CanStop)>("SELECT DISTINCT code, member_can_stop FROM sms_template")).ToDictionary(x => x.Code, x => x.CanStop);
        var recent = (await conn.QueryAsync<MessageRow>(MessageSelect + " WHERE x.member_id = @memberId ORDER BY x.id DESC LIMIT 20", new { memberId })).Select(Map).ToList();
        return new SmsMemberPrefs(m.Id, m.Phone, SmsText.Mobile(m.Phone) is not null, m.SmsLang, m.SmsStopped,
            Codes.Where(canStop.ContainsKey).Select(c => new SmsMemberChoice(c, canStop[c], !canStop[c] || !m.SmsStopped.Contains(c))).ToList(), recent);
    }

    public static async Task<SmsMemberPrefs> SaveMemberAsync(NpgsqlConnection conn, RequestContext ctx, long memberId, SmsMemberPrefsInput req)
    {
        ctx.Require("member.edit");
        if (req.Lang is not ("kn" or "en")) throw new DomainException("VALIDATION", "choose Kannada or English");
        var canStop = (await conn.QueryAsync<string>("SELECT DISTINCT code FROM sms_template WHERE member_can_stop")).ToHashSet();
        var bad = req.Stopped.Where(c => !canStop.Contains(c)).ToList();
        if (bad.Count > 0) throw new DomainException("VALIDATION", "withdrawal, pigmy and gold messages cannot be stopped: they protect the member");
        await conn.InTransactionAsync(async tx =>
        {
            var before = await conn.QuerySingleOrDefaultAsync<(string Lang, string Stopped)?>(
                "SELECT sms_lang, array_to_string(sms_stopped, ',') FROM member WHERE id = @memberId FOR UPDATE", new { memberId }, tx) ?? throw DomainException.NotFound("Member");
            var stopped = req.Stopped.Distinct().OrderBy(x => x, StringComparer.Ordinal).ToArray();
            await conn.ExecuteAsync("UPDATE member SET sms_lang = @lang, sms_stopped = @stopped WHERE id = @memberId", new { lang = req.Lang, stopped, memberId }, tx);
            await Audit.WriteAsync(conn, tx, ctx, "MEMBER_SMS_CHANGED", "member", memberId.ToString(CultureInfo.InvariantCulture),
                new { before = new { before.Lang, before.Stopped }, after = new { lang = req.Lang, stopped } });
            return 0;
        });
        return await MemberAsync(conn, ctx, memberId);
    }
}

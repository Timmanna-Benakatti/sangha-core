using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Sangha.Core.Loans;

namespace Sangha.Tests;

public sealed class TermLoanMathTests
{
    [Fact]
    public void Emi_and_schedule_follow_the_reducing_balance()
    {
        Assert.Equal(3370m, TermLoanMath.Emi(100000, 13, 36));                    // 3,369.40 rounded up
        var s = TermLoanMath.Schedule(60000, 13, 24, new DateOnly(2026, 10, 30));
        Assert.Equal(24, s.Count);
        Assert.Equal(60000m, s.Sum(r => r.Principal));
        Assert.Equal(650m, s[0].Interest);                                        // 60,000 × 13% ÷ 12
        Assert.Equal(new DateOnly(2026, 11, 30), s[0].DueOn);
        Assert.Equal(0m, s[^1].Balance);
    }

    [Fact]
    public void Late_instalments_carry_penal_interest_from_their_due_date()
    {
        var s = TermLoanMath.Schedule(60000, 13, 24, new DateOnly(2026, 10, 30));
        var d = TermLoanMath.Dues(s, 60000, 0, 13, 2, new DateOnly(2026, 10, 30), 0, 0, new DateOnly(2026, 12, 10));
        Assert.Equal(1, d.EmisOverdue);
        Assert.Equal(10, d.DaysOverdue);
        Assert.Equal(s[0].Principal, d.OverduePrincipal);
        Assert.Equal(TermLoanMath.SimpleInterest(60000, 13, 41), d.Interest);
        Assert.Equal(TermLoanMath.SimpleInterest(s[0].Principal, 2, 10), d.Penal);
        Assert.Equal(d.OverduePrincipal + d.Interest + d.Penal, d.DueNow);
        // On time: nothing overdue
        var ok = TermLoanMath.Dues(s, 60000, 0, 13, 2, new DateOnly(2026, 10, 30), 0, 0, new DateOnly(2026, 11, 30));
        Assert.Equal(0, ok.EmisOverdue);
        Assert.Equal(new DateOnly(2026, 11, 30), ok.NextDueOn);
    }
}

/// <summary>A member loan from application with sureties, through the manager's sanction, a late instalment, to closing.</summary>
public sealed class TermLoanTests(TermLoanFixture api) : IClassFixture<TermLoanFixture>
{
    private static decimal Dec(JsonElement e) => decimal.Parse(e.ValueKind == JsonValueKind.String ? e.GetString()! : e.GetRawText(), System.Globalization.CultureInfo.InvariantCulture);
    private static async Task<decimal> BalanceAsync(HttpClient c, string acct) => Dec((await (await c.GetAsync($"/api/accounts/{acct}")).BodyAsync()).GetProperty("balance"));
    private static object Apply(long member, long[] sureties, decimal amount = 60000, int months = 24, string scheme = "PL") =>
        new { memberId = member, schemeCode = scheme, amount, months, purpose = "Shop stock", sureties, disburseTo = "SB", remarks = (string?)null, idempotencyKey = Json.Key() };

    [Fact]
    public async Task A_member_loan_with_sureties_from_application_to_closing()
    {
        var clerk = await api.LoginAsync("clerk1");
        var cashier = await api.LoginAsync("cashier1");
        var manager = await api.LoginAsync("manager1");

        // Sureties are checked: not the borrower, and enough of them
        var own = await (await clerk.PostAsJsonAsync("/api/loans/quote", new { memberId = 1, schemeCode = "PL", amount = 60000, months = 24, sureties = new[] { 1L, 2L } })).BodyAsync();
        Assert.Contains("own loan", own.GetProperty("problem").GetString());
        var one = await (await clerk.PostAsJsonAsync("/api/loans/quote", new { memberId = 1, schemeCode = "PL", amount = 60000, months = 24, sureties = new[] { 2L } })).BodyAsync();
        Assert.Contains("at least 2", one.GetProperty("problem").GetString());
        var quote = await (await clerk.PostAsJsonAsync("/api/loans/quote", new { memberId = 1, schemeCode = "PL", amount = 60000, months = 24, sureties = new[] { 2L, 3L } })).BodyAsync();
        Assert.Equal(JsonValueKind.Null, quote.GetProperty("problem").ValueKind);
        Assert.Equal(2853m, Dec(quote.GetProperty("emi")));
        Assert.Equal(300m, Dec(quote.GetProperty("processingFee")));             // 0.5%

        // The clerk applies; it waits for the manager
        var applied = await (await clerk.PostAsJsonAsync("/api/loans", Apply(1, [2, 3]))).BodyAsync();
        Assert.Equal("PENDING", applied.GetProperty("status").GetString());
        var id = applied.GetProperty("id").GetInt64();
        var approvals = await (await manager.GetAsync("/api/approvals")).BodyAsync();
        var request = approvals.EnumerateArray().Single(a => a.GetProperty("kind").GetString() == "TERM_LOAN");
        Assert.Equal(id, request.GetProperty("termLoanId").GetInt64());

        // A member may stand surety for two running loans at most
        var second = await (await clerk.PostAsJsonAsync("/api/loans", Apply(3, [2, 1], 20000, 12))).BodyAsync();
        var third = await (await clerk.PostAsJsonAsync("/api/loans/quote", new { memberId = 1, schemeCode = "AGRI", amount = 10000, months = 12, sureties = new[] { 2L, 3L } })).BodyAsync();
        Assert.Contains("Already surety for 2", third.GetProperty("problem").GetString());
        (await manager.PostAsJsonAsync($"/api/approvals/{second.GetProperty("requestId").GetInt64()}/reject", new { reason = "Not now" })).EnsureSuccessStatusCode();

        // Sanction pays the loan, less the fee, into savings
        var sb = await BalanceAsync(manager, "SB-KLD-000001");
        (await manager.PostAsync($"/api/approvals/{request.GetProperty("id").GetInt64()}/approve", null)).EnsureSuccessStatusCode();
        Assert.Equal(sb + 59700, await BalanceAsync(manager, "SB-KLD-000001"));
        var loan = await (await clerk.GetAsync($"/api/loans/{id}")).BodyAsync();
        Assert.Equal("ACTIVE", loan.GetProperty("status").GetString());
        Assert.Equal(2, loan.GetProperty("sureties").GetArrayLength());
        Assert.Equal(24, loan.GetProperty("schedule").GetArrayLength());

        // Ten days after the first instalment fell due
        await api.HandOverAllCashAsync();
        Assert.Equal(HttpStatusCode.OK, (await manager.PostAsync("/api/day/close", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await manager.PostAsJsonAsync("/api/day/open", new { businessDate = "2026-12-10" })).StatusCode);
        var late = await (await clerk.GetAsync($"/api/loans/{id}")).BodyAsync();
        var dues = late.GetProperty("dues");
        Assert.Equal(1, dues.GetProperty("emisOverdue").GetInt32());
        Assert.Equal(10, dues.GetProperty("daysOverdue").GetInt32());
        Assert.Equal(TermLoanMath.SimpleInterest(60000, 13, 41), Dec(dues.GetProperty("interest")));
        Assert.True(Dec(dues.GetProperty("penal")) > 0);
        Assert.Equal("OVERDUE", late.GetProperty("schedule")[0].GetProperty("status").GetString());
        var overdue = await (await manager.GetAsync("/api/loans?view=OVERDUE")).BodyAsync();
        Assert.Equal(1, overdue.GetProperty("overdue").GetInt32());

        // Paying what is due brings it up to date
        var dueNow = Dec(dues.GetProperty("dueNow"));
        var paid = await (await cashier.PostAsJsonAsync($"/api/loans/{id}/pay", new { amount = dueNow.ToString(System.Globalization.CultureInfo.InvariantCulture), via = "CASH", idempotencyKey = Json.Key() })).BodyAsync();
        Assert.Equal(Dec(dues.GetProperty("penal")), Dec(paid.GetProperty("penal")));
        var after = await (await clerk.GetAsync($"/api/loans/{id}")).BodyAsync();
        Assert.Equal(0, after.GetProperty("dues").GetProperty("emisOverdue").GetInt32());
        Assert.Equal("PAID", after.GetProperty("schedule")[0].GetProperty("status").GetString());

        // Closing early: the rest of the loan with today's interest, from savings
        var toClose = Dec(after.GetProperty("dues").GetProperty("toClose"));
        Assert.Equal("USE_CLOSE", (await (await cashier.PostAsJsonAsync($"/api/loans/{id}/pay", new { amount = toClose.ToString(System.Globalization.CultureInfo.InvariantCulture), via = "CASH", idempotencyKey = Json.Key() })).BodyAsync()).GetProperty("code").GetString());
        var closed = await (await cashier.PostAsJsonAsync($"/api/loans/{id}/close", new { via = "SB", idempotencyKey = Json.Key() })).BodyAsync();
        Assert.True(closed.GetProperty("closed").GetBoolean());
        var done = await (await clerk.GetAsync($"/api/loans/{id}")).BodyAsync();
        Assert.Equal("CLOSED", done.GetProperty("status").GetString());
        // The sureties are freed
        Assert.Empty((await (await clerk.GetAsync("/api/members/2/guarantees")).BodyAsync()).EnumerateArray());
        var tb = await (await manager.GetAsync("/api/reports/trial-balance")).BodyAsync();
        Assert.Equal(Dec(tb.GetProperty("totalDebit")), Dec(tb.GetProperty("totalCredit")));
    }
}

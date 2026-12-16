using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Sangha.Core.Loans;

namespace Sangha.Tests;

/// <summary>
/// The books and statements agree with the trial balance: cash book, receipts and payments, profit and loss, balance sheet,
/// the loan demand/collection register and the member statement.
/// </summary>
public sealed class ReportTests(ReportFixture api) : IClassFixture<ReportFixture>
{
    private static decimal Dec(JsonElement e) => decimal.Parse(e.ValueKind == JsonValueKind.String ? e.GetString()! : e.GetRawText(), CultureInfo.InvariantCulture);

    [Fact]
    public async Task Statements_agree_with_the_trial_balance()
    {
        var manager = await api.LoginAsync("manager1");
        var cashier = await api.LoginAsync("cashier1");
        var clerk = await api.LoginAsync("clerk1");

        // A manager's loan is sanctioned at once: ₹60,000 over 24 months, into savings, on 30-10-2026
        var applied = await (await manager.PostAsJsonAsync("/api/loans", new
        {
            memberId = 1, schemeCode = "PL", amount = 60000, months = 24, purpose = "Shop stock", sureties = new[] { 2L, 3L },
            disburseTo = "SB", remarks = (string?)null, idempotencyKey = Json.Key(),
        })).BodyAsync();
        var id = applied.GetProperty("id").GetInt64();
        Assert.Equal("ACTIVE", applied.GetProperty("status").GetString());

        // Ten days after the first instalment: ₹200 in cash covers only part of the interest
        await api.HandOverAllCashAsync();
        Assert.Equal(HttpStatusCode.OK, (await manager.PostAsync("/api/day/close", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await manager.PostAsJsonAsync("/api/day/open", new { businessDate = "2026-12-10" })).StatusCode);
        var paid = await (await cashier.PostAsJsonAsync($"/api/loans/{id}/pay", new { amount = "200", via = "CASH", idempotencyKey = Json.Key() })).BodyAsync();
        Assert.Equal(0m, Dec(paid.GetProperty("principal")));
        // The loan's history still shows it, though no line touched the loan account
        var loan = await (await clerk.GetAsync($"/api/loans/{id}")).BodyAsync();
        Assert.Contains(loan.GetProperty("transactions").EnumerateArray(), t => t.GetProperty("kind").GetString() == "PAYMENT"
            && Dec(t.GetProperty("interest")) + Dec(t.GetProperty("penal")) == 200 && Dec(t.GetProperty("principal")) == 0);
        var penal = Dec(paid.GetProperty("penal"));
        Assert.True(penal > 0);                                                  // penal on the late instalment is taken first

        const string from = "2026-04-01", to = "2027-03-31", asOf = "2026-12-10";
        var tb = await (await manager.GetAsync($"/api/reports/trial-balance?asOf={asOf}")).BodyAsync();
        Assert.Equal(Dec(tb.GetProperty("totalDebit")), Dec(tb.GetProperty("totalCredit")));
        decimal Tb(params string[] codes) => tb.GetProperty("rows").EnumerateArray()
            .Where(r => codes.Contains(r.GetProperty("glCode").GetString())).Sum(r => Dec(r.GetProperty("debit")) - Dec(r.GetProperty("credit")));

        // Cash book ends with the cash the trial balance shows
        var cb = await (await manager.GetAsync($"/api/reports/cash-book?from={from}&to={asOf}")).BodyAsync();
        Assert.Equal(Tb("3101", "3102", "3103"), Dec(cb.GetProperty("closing")));
        Assert.Equal(Dec(cb.GetProperty("opening")) + Dec(cb.GetProperty("receipts")) - Dec(cb.GetProperty("payments")), Dec(cb.GetProperty("closing")));
        var day = cb.GetProperty("days").EnumerateArray().Single(d => d.GetProperty("date").GetString() == asOf);
        Assert.Contains(day.GetProperty("lines").EnumerateArray(), l => Dec(l.GetProperty("receipt")) == 200);

        // Receipts and payments: opening + receipts − payments = closing cash and bank
        var rp = await (await manager.GetAsync($"/api/reports/receipts-payments?from={from}&to={asOf}")).BodyAsync();
        Assert.Equal(Dec(rp.GetProperty("openingTotal")) + Dec(rp.GetProperty("receiptTotal")) - Dec(rp.GetProperty("paymentTotal")), Dec(rp.GetProperty("closingTotal")));
        Assert.Equal(Tb("3101", "3102", "3103", "3201", "3202"), Dec(rp.GetProperty("closingTotal")));
        Assert.Contains(rp.GetProperty("receipts").EnumerateArray(), h => h.GetProperty("glCode").GetString() == "4102" && Dec(h.GetProperty("amount")) == 200 - penal);

        // Accounts report: movements balance; balance-sheet heads close at the trial balance figure
        var ac = await (await manager.GetAsync($"/api/reports/accounts?from={from}&to={asOf}")).BodyAsync();
        Assert.Equal(Dec(ac.GetProperty("totalDebit")), Dec(ac.GetProperty("totalCredit")));
        foreach (var r in ac.GetProperty("rows").EnumerateArray().Where(r => r.GetProperty("statement").GetString() == "BS"))
            Assert.Equal(Tb(r.GetProperty("glCode").GetString()!), Dec(r.GetProperty("closing")));

        // Cash and bank position closes where receipts and payments does
        var cbp = await (await manager.GetAsync($"/api/reports/cash-bank?from={from}&to={asOf}")).BodyAsync();
        Assert.Equal(Dec(rp.GetProperty("closingTotal")), Dec(cbp.GetProperty("totalClosing")));
        Assert.Equal(Tb("3101", "3102", "3103"), Dec(cbp.GetProperty("cashClosing")));

        // Profit and loss for the year so far is the balance sheet's profit for the year; the balance sheet balances
        var pl = await (await manager.GetAsync($"/api/reports/profit-loss?from={from}&to={asOf}")).BodyAsync();
        var bs = await (await manager.GetAsync($"/api/reports/balance-sheet?asOf={asOf}")).BodyAsync();
        Assert.Equal(Dec(bs.GetProperty("totalLiabilities")), Dec(bs.GetProperty("totalAssets")));
        Assert.Equal(Dec(pl.GetProperty("netProfit")), Dec(bs.GetProperty("profitThisYear")));
        Assert.Equal("2026-27", bs.GetProperty("financialYear").GetString());

        // Demand register for 1–10 December: the first instalment is in arrears; the ₹200 went to penal and interest, nothing to principal
        var first = TermLoanMath.Schedule(60000, 13, 24, new DateOnly(2026, 10, 30))[0];
        var dcb = await (await manager.GetAsync("/api/reports/loan-dcb?from=2026-12-01&to=2026-12-10")).BodyAsync();
        var row = dcb.GetProperty("groups").EnumerateArray().SelectMany(g => g.GetProperty("rows").EnumerateArray()).Single(r => r.GetProperty("loanId").GetInt64() == id);
        Assert.Equal(first.Principal, Dec(row.GetProperty("arrearsStart")));
        Assert.Equal(0m, Dec(row.GetProperty("currentDemand")));
        Assert.Equal(0m, Dec(row.GetProperty("principalCollected")));
        Assert.Equal(200m - penal, Dec(row.GetProperty("interestCollected")));
        Assert.Equal(penal, Dec(row.GetProperty("penalCollected")));
        Assert.Equal(first.Principal, Dec(row.GetProperty("overdueEnd")));
        Assert.Equal(10, row.GetProperty("daysOverdue").GetInt32());
        Assert.Equal("OVERDUE", row.GetProperty("status").GetString());
        Assert.Equal(0m, Dec(row.GetProperty("recoveryPct")));

        // Member statement: the loan with its balance; the surety sees the guarantee
        var st = await (await clerk.GetAsync($"/api/members/1/statement?from={from}&to={to}")).BodyAsync();
        var acct = st.GetProperty("accounts").EnumerateArray().Single(a => a.GetProperty("productCode").GetString() == "SL");
        Assert.Equal(60000m, Dec(acct.GetProperty("closing")));
        Assert.True(acct.GetProperty("isLoan").GetBoolean());
        var surety = await (await clerk.GetAsync($"/api/members/2/statement?from={from}&to={to}")).BodyAsync();
        Assert.Single(surety.GetProperty("guarantees").EnumerateArray());

        // Only managers and auditors see all branches together
        Assert.Equal(HttpStatusCode.Forbidden, (await clerk.GetAsync($"/api/reports/balance-sheet?asOf={asOf}&allBranches=true")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await manager.GetAsync($"/api/reports/balance-sheet?asOf={asOf}&allBranches=true")).StatusCode);
    }
}

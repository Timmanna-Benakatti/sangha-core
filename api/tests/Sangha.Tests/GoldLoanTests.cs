using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Sangha.Core.Loans;

namespace Sangha.Tests;

/// <summary>Gold loans from appraisal to the ornaments going back, with the money checked in the books.</summary>
public sealed class GoldLoanTests(GoldFixture api) : IClassFixture<GoldFixture>
{
    private static decimal Dec(JsonElement e) => decimal.Parse(e.ValueKind == JsonValueKind.String ? e.GetString()! : e.GetRawText(), System.Globalization.CultureInfo.InvariantCulture);
    private async Task<decimal> BalanceAsync(HttpClient c, string accountNo) => Dec((await (await c.GetAsync($"/api/accounts/{accountNo}")).BodyAsync()).GetProperty("balance"));
    private async Task<decimal> DrawerAsync(HttpClient c) => Dec((await (await c.GetAsync("/api/teller/drawer")).BodyAsync()).GetProperty("balance"));

    private static object[] Chain(decimal grams, decimal deduction = 0, decimal carat = 22) =>
        [new { kind = "CHAIN", description = "Gold chain", pieces = 1, grossWeight = grams, deduction, carat }];

    private static readonly string Jpeg = Convert.ToBase64String([0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46, 0x49, 0x46]);
    private static object[] Photos(int n = 1) => Enumerable.Range(1, n).Select(i => (object)new { contentType = "image/jpeg", base64 = Jpeg, caption = $"Photo {i}" }).ToArray();

    private static object Loan(long memberId, string amount, object[] items, string to, string? packet, string scheme = "GL12", object[]? photos = null) =>
        new { memberId, schemeCode = scheme, amount, months = (int?)null, items, disburseTo = to, packetNo = packet, appraiser = "Ramappa", remarks = (string?)null,
              idempotencyKey = Json.Key(), photos = photos ?? Photos() };

    [Fact]
    public async Task A_gold_loan_runs_its_whole_life_and_the_books_follow()
    {
        var cashier = await api.LoginAsync("cashier1");
        var clerk = await api.LoginAsync("clerk1");
        var manager = await api.LoginAsync("manager1");

        // Valuation: 19.5 g net of 22 carat at ₹14,200; the per-gram cap of ₹10,000 sets the limit
        var quote = await (await cashier.PostAsJsonAsync("/api/gold/quote", new { schemeCode = "GL12", items = Chain(20m, 0.5m), amount = "100000" })).BodyAsync();
        Assert.Equal(19.5m, Dec(quote.GetProperty("fineWeight")));
        var mixed = await (await cashier.PostAsJsonAsync("/api/gold/quote", new { schemeCode = "GL12", items = new object[] {
            new { kind = "RING", description = (string?)null, pieces = 1, grossWeight = 6.2m, deduction = 0m, carat = 24m } } })).BodyAsync();
        Assert.Equal("6.764", mixed.GetProperty("fineWeight").GetString());   // weights keep three places
        Assert.Equal(276900m, Dec(quote.GetProperty("goldValue")));
        Assert.Equal(195000m, Dec(quote.GetProperty("eligible")));
        Assert.Equal(250m, Dec(quote.GetProperty("processingFee")));
        Assert.Equal(99700m, Dec(quote.GetProperty("netPayout")));
        Assert.Equal(DateOnly.Parse("2027-10-30"), DateOnly.Parse(quote.GetProperty("dueDate").GetString()!));
        Assert.Equal("NOT_ELIGIBLE", (await (await cashier.PostAsJsonAsync("/api/gold", Loan(1, "200000", Chain(20m, 0.5m), "CASH", "P-1"))).BodyAsync()).GetProperty("code").GetString());

        // The cashier's drawer must hold the cash to pay out
        Assert.Equal("DRAWER_SHORT", (await (await cashier.PostAsJsonAsync("/api/gold", Loan(1, "100000", Chain(20m, 0.5m), "CASH", "P-001"))).BodyAsync()).GetProperty("code").GetString());
        await cashier.PostAsJsonAsync("/api/accounts/SB-KLD-000001/deposits", new { amount = "150000.00", idempotencyKey = Json.Key() });

        // The cashier enters it; it waits for the manager and nothing moves yet
        var drawerBefore = await DrawerAsync(cashier);
        var applied = await (await cashier.PostAsJsonAsync("/api/gold", Loan(1, "100000", Chain(20m, 0.5m), "CASH", "p-001"))).BodyAsync();
        Assert.Equal("PENDING", applied.GetProperty("status").GetString());
        var loanId = applied.GetProperty("id").GetInt64();
        Assert.Equal(drawerBefore, await DrawerAsync(cashier));
        Assert.Equal("PACKET_IN_USE", (await (await clerk.PostAsJsonAsync("/api/gold", Loan(2, "10000", Chain(5m), "SB", "P-001"))).BodyAsync()).GetProperty("code").GetString());
        Assert.Equal(HttpStatusCode.Forbidden, (await cashier.PostAsync($"/api/approvals/{applied.GetProperty("requestId").GetInt64()}/approve", null)).StatusCode);

        // The manager sanctions it on the approvals page; cash goes out of the cashier's drawer, fees to income
        var approvals = (await (await manager.GetAsync("/api/approvals")).BodyAsync()).EnumerateArray().ToList();
        Assert.Contains(approvals, a => a.GetProperty("kind").GetString() == GoldLoanService.RequestKind && a.GetProperty("ownerName").GetString() == "Ravi"
            && a.GetProperty("goldLoanId").GetInt64() == loanId);
        var approveRes = await manager.PostAsync($"/api/approvals/{applied.GetProperty("requestId").GetInt64()}/approve", null);
        Assert.True(approveRes.StatusCode == HttpStatusCode.OK, await approveRes.Content.ReadAsStringAsync());
        var loan = await (await cashier.GetAsync($"/api/gold/{loanId}")).BodyAsync();
        Assert.Equal(1, loan.GetProperty("photos").GetArrayLength());
        Assert.Equal(HttpStatusCode.OK, (await cashier.GetAsync($"/api/gold/{loanId}/photos/1")).StatusCode);
        Assert.Equal("ACTIVE", loan.GetProperty("status").GetString());
        var loanNo = loan.GetProperty("accountNo").GetString()!;
        Assert.StartsWith("GL-KLD-", loanNo);
        Assert.Equal("P-001", loan.GetProperty("packetNo").GetString());
        Assert.Equal(100000m, await BalanceAsync(cashier, loanNo));
        Assert.Equal(drawerBefore - 99700m, await DrawerAsync(cashier));
        Assert.Single(loan.GetProperty("items").EnumerateArray());
        Assert.Equal("DISBURSE", loan.GetProperty("transactions")[0].GetProperty("kind").GetString());
        Assert.Equal(300m, Dec(loan.GetProperty("transactions")[0].GetProperty("fees")));

        // A manager's own entry is sanctioned at once, here into the member's savings
        var sbBefore = await BalanceAsync(manager, "SB-KLD-000002");
        var direct = await (await manager.PostAsJsonAsync("/api/gold", Loan(2, "20000", Chain(10m), "SB", "P-002"))).BodyAsync();
        Assert.Equal("ACTIVE", direct.GetProperty("status").GetString());
        Assert.Equal(sbBefore + 19900m, await BalanceAsync(manager, "SB-KLD-000002"));

        // A rejected application frees its packet
        var rejected = await (await clerk.PostAsJsonAsync("/api/gold", Loan(3, "10000", Chain(5m), "SB", "P-003"))).BodyAsync();
        Assert.Equal(HttpStatusCode.NoContent, (await manager.PostAsJsonAsync($"/api/approvals/{rejected.GetProperty("requestId").GetInt64()}/reject", new { reason = "Purity doubtful" })).StatusCode);
        Assert.Equal("REJECTED", (await (await clerk.GetAsync($"/api/gold/{rejected.GetProperty("id").GetInt64()}")).BodyAsync()).GetProperty("status").GetString());
        Assert.Equal("PENDING", (await (await clerk.PostAsJsonAsync("/api/gold", Loan(3, "10000", Chain(5m), "SB", "P-003"))).BodyAsync()).GetProperty("status").GetString());

        // Closing the same day still charges the 15-day minimum
        var directId = direct.GetProperty("id").GetInt64();
        var d2 = await (await manager.GetAsync($"/api/gold/{directId}")).BodyAsync();
        Assert.Equal(0m, Dec(d2.GetProperty("dues").GetProperty("interest")));
        Assert.Equal(94.52m, Dec(d2.GetProperty("closingDues").GetProperty("interest")));
        var closed2 = await (await manager.PostAsJsonAsync($"/api/gold/{directId}/close", new { via = "SB", releasedTo = (string?)null, idempotencyKey = Json.Key(), photos = Photos() })).BodyAsync();
        Assert.True(closed2.GetProperty("closed").GetBoolean());
        Assert.Equal(94.52m, Dec(closed2.GetProperty("interest")));
        var after2 = await (await manager.GetAsync($"/api/gold/{directId}")).BodyAsync();
        Assert.Equal("Lakshmi", after2.GetProperty("releasedTo").GetString());
        Assert.Equal(sbBefore + 19900m - 20094.52m, await BalanceAsync(manager, "SB-KLD-000002"));

        // A month on: a part payment clears the interest first, the rest reduces the loan
        await manager.PostAsJsonAsync("/api/approvals/0/approve", new { }); // nothing to approve; the pending P-003 stays pending
        var pending = (await (await manager.GetAsync("/api/approvals")).BodyAsync()).EnumerateArray().Single(a => a.GetProperty("kind").GetString() == GoldLoanService.RequestKind);
        Assert.Equal(HttpStatusCode.NoContent, (await manager.PostAsJsonAsync($"/api/approvals/{pending.GetProperty("id").GetInt64()}/reject", new { reason = "Member withdrew" })).StatusCode);
        await api.HandOverAllCashAsync();
        Assert.Equal(HttpStatusCode.OK, (await manager.PostAsync("/api/day/close", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await manager.PostAsJsonAsync("/api/day/open", new { businessDate = "2026-12-01" })).StatusCode);
        var dues = (await (await cashier.GetAsync($"/api/gold/{loanId}")).BodyAsync()).GetProperty("dues");
        Assert.Equal(1008.22m, Dec(dues.GetProperty("interest")));
        var paid = await (await cashier.PostAsJsonAsync($"/api/gold/{loanId}/pay", new { amount = "5000", via = "CASH", idempotencyKey = Json.Key() })).BodyAsync();
        Assert.Equal(1008.22m, Dec(paid.GetProperty("interest")));
        Assert.Equal(3991.78m, Dec(paid.GetProperty("principal")));
        Assert.Equal(96008.22m, await BalanceAsync(cashier, loanNo));
        Assert.Equal("USE_CLOSE", (await (await cashier.PostAsJsonAsync($"/api/gold/{loanId}/pay", new { amount = "200000", via = "CASH", idempotencyKey = Json.Key() })).BodyAsync()).GetProperty("code").GetString());

        // Past the due date: penal interest for the overdue days, then the loan is closed and the gold handed back
        await api.HandOverAllCashAsync();
        Assert.Equal(HttpStatusCode.OK, (await manager.PostAsync("/api/day/close", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await manager.PostAsJsonAsync("/api/day/open", new { businessDate = "2027-11-15" })).StatusCode);
        var overdue = await (await manager.GetAsync("/api/gold?view=OVERDUE")).BodyAsync();
        Assert.Equal(1, overdue.GetProperty("overdue").GetInt32());
        var late = (await (await cashier.GetAsync($"/api/gold/{loanId}")).BodyAsync()).GetProperty("dues");
        var interest = GoldMath.SimpleInterest(96008.22m, 11.5m, 349);
        var penal = GoldMath.SimpleInterest(96008.22m, 2, 16);
        Assert.Equal(interest, Dec(late.GetProperty("interest")));
        Assert.Equal(penal, Dec(late.GetProperty("penal")));
        var drawerAtClose = await DrawerAsync(cashier);
        // No handover photo, no closing
        Assert.Equal("PHOTO_REQUIRED", (await (await cashier.PostAsJsonAsync($"/api/gold/{loanId}/close", new { via = "CASH", releasedTo = "Ravi", idempotencyKey = Json.Key() })).BodyAsync()).GetProperty("code").GetString());
        var closed = await (await cashier.PostAsJsonAsync($"/api/gold/{loanId}/close", new { via = "CASH", releasedTo = "Ravi (in person)", idempotencyKey = Json.Key(), photos = Photos(2) })).BodyAsync();
        Assert.Equal(penal, Dec(closed.GetProperty("penal")));
        Assert.Equal(0m, await BalanceAsync(cashier, loanNo));
        Assert.Equal(drawerAtClose + 96008.22m + interest + penal, await DrawerAsync(cashier));
        var final = await (await cashier.GetAsync($"/api/gold/{loanId}")).BodyAsync();
        Assert.Equal("CLOSED", final.GetProperty("status").GetString());
        Assert.Equal("Ravi (in person)", final.GetProperty("releasedTo").GetString());
        Assert.Equal(["DISBURSE", "PAYMENT", "CLOSURE"], final.GetProperty("transactions").EnumerateArray().Select(t => t.GetProperty("kind").GetString()!).ToArray());
        Assert.Equal(1008.22m + interest, Dec(final.GetProperty("interestPaid")));

        // The registers, and the books still balance
        var list = await (await manager.GetAsync("/api/gold?view=CLOSED")).BodyAsync();
        Assert.Equal(2, list.GetProperty("count").GetInt32());
        Assert.Equal(0, list.GetProperty("active").GetInt32());
        var tb = await (await manager.GetAsync("/api/reports/trial-balance")).BodyAsync();
        Assert.Equal(Dec(tb.GetProperty("totalDebit")), Dec(tb.GetProperty("totalCredit")));
    }

    [Fact]
    public async Task Rates_and_schemes_are_for_the_manager()
    {
        var clerk = await api.LoginAsync("clerk1");
        var manager = await api.LoginAsync("manager1");
        Assert.Equal(HttpStatusCode.Forbidden, (await clerk.PostAsJsonAsync("/api/gold/rates", new { rate22k = 14500 })).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await manager.PostAsJsonAsync("/api/gold/rates", new { rate22k = 50 })).StatusCode);
        var set = await (await manager.PostAsJsonAsync("/api/gold/rates", new { rate22k = 14300, note = "Morning rate" })).BodyAsync();
        Assert.Equal(14300m, Dec(set.GetProperty("rate22k")));
        var schemes = (await (await manager.GetAsync("/api/gold/schemes")).BodyAsync()).EnumerateArray().ToList();
        var gl12 = schemes.Single(s => s.GetProperty("code").GetString() == "GL12");
        Assert.Equal(11.5m, Dec(gl12.GetProperty("rate")));
        var changed = JsonSerializer.Deserialize<Dictionary<string, object?>>(gl12.GetRawText())!;
        changed["rate"] = 12.0m;
        Assert.Equal(HttpStatusCode.Forbidden, (await clerk.PutAsJsonAsync("/api/gold/schemes/GL12", changed)).StatusCode);
        Assert.Equal(12.0m, Dec((await (await manager.PutAsJsonAsync("/api/gold/schemes/GL12", changed)).BodyAsync()).GetProperty("rate")));
        changed["rate"] = 11.5m;
        await manager.PutAsJsonAsync("/api/gold/schemes/GL12", changed);
        var log = await (await manager.GetAsync("/api/audit?category=SETTINGS")).BodyAsync();
        Assert.Contains(log.GetProperty("items").EnumerateArray(), i => i.GetProperty("action").GetString() == "GOLD_RATE_SET");
    }
}

/// <summary>Photos of the ornaments and packet numbers, on a sangha of their own so the loan counts above stay exact.</summary>
public sealed class GoldPhotoTests(GoldPhotoFixture api) : IClassFixture<GoldPhotoFixture>
{
    private static readonly string Jpeg = Convert.ToBase64String([0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46, 0x49, 0x46]);
    private static object[] Photos(int n = 1) => Enumerable.Range(1, n).Select(i => (object)new { contentType = "image/jpeg", base64 = Jpeg, caption = $"Photo {i}" }).ToArray();
    private static object[] Chain(decimal grams) => [new { kind = "CHAIN", description = "Gold chain", pieces = 1, grossWeight = grams, deduction = 0m, carat = 22m }];
    private static object Loan(long memberId, string amount, object[] items, string to, string? packet, object[]? photos = null) =>
        new { memberId, schemeCode = "GL12", amount, months = (int?)null, items, disburseTo = to, packetNo = packet, appraiser = "Ramappa", remarks = (string?)null,
              idempotencyKey = Json.Key(), photos = photos ?? Photos() };

    [Fact]
    public async Task Every_pledge_has_photos_and_a_packet_number()
    {
        var manager = await api.LoginAsync("manager1");

        // No photo, no loan
        var none = await manager.PostAsJsonAsync("/api/gold", Loan(3, "10000", Chain(5m), "SB", null, photos: []));
        Assert.Equal("PHOTO_REQUIRED", (await none.BodyAsync()).GetProperty("code").GetString());
        var notImage = Loan(3, "10000", Chain(5m), "SB", null, photos: [new { contentType = "image/jpeg", base64 = Convert.ToBase64String("not an image"u8.ToArray()), caption = (string?)null }]);
        Assert.Equal("VALIDATION", (await (await manager.PostAsJsonAsync("/api/gold", notImage)).BodyAsync()).GetProperty("code").GetString());

        // A blank packet number takes the next free one
        var next = (await (await manager.GetAsync("/api/gold/next-packet")).BodyAsync()).GetProperty("packetNo").GetString()!;
        Assert.Matches(@"^P-\d{4}$", next);
        var opened = await (await manager.PostAsJsonAsync("/api/gold", Loan(3, "10000", Chain(5m), "SB", null, photos: Photos(2)))).BodyAsync();
        var id = opened.GetProperty("id").GetInt64();
        var loan = await (await manager.GetAsync($"/api/gold/{id}")).BodyAsync();
        Assert.Equal(next, loan.GetProperty("packetNo").GetString());
        Assert.Equal(2, loan.GetProperty("photos").GetArrayLength());
        Assert.NotEqual(next, (await (await manager.GetAsync("/api/gold/next-packet")).BodyAsync()).GetProperty("packetNo").GetString());

        // More photos can be added while the gold is held
        var added = await manager.PostAsJsonAsync($"/api/gold/{id}/photos", new { contentType = "image/jpeg", base64 = Jpeg, caption = "Hallmark" });
        Assert.Equal(HttpStatusCode.OK, added.StatusCode);
        Assert.Equal(3, (await added.BodyAsync()).GetArrayLength());
        Assert.Equal(HttpStatusCode.NotFound, (await manager.GetAsync($"/api/gold/{id}/photos/9")).StatusCode);
    }

    [Fact]
    public async Task The_handover_is_photographed_beside_the_pledge()
    {
        var manager = await api.LoginAsync("manager1");
        var id = (await (await manager.PostAsJsonAsync("/api/gold", Loan(1, "10000", Chain(5m), "SB", null, photos: Photos(1)))).BodyAsync()).GetProperty("id").GetInt64();
        var closed = await manager.PostAsJsonAsync($"/api/gold/{id}/close", new { via = "SB", releasedTo = (string?)null, idempotencyKey = Json.Key(), photos = Photos(2) });
        Assert.Equal(HttpStatusCode.OK, closed.StatusCode);
        var loan = await (await manager.GetAsync($"/api/gold/{id}")).BodyAsync();
        var stages = loan.GetProperty("photos").EnumerateArray().Select(p => p.GetProperty("stage").GetString()).ToList();
        Assert.Equal(["PLEDGE", "RELEASE", "RELEASE"], stages);
        Assert.Equal(HttpStatusCode.OK, (await manager.GetAsync($"/api/gold/{id}/photos/3")).StatusCode);
        // Once the gold has gone back, nothing more is added
        Assert.Equal(HttpStatusCode.Conflict, (await manager.PostAsJsonAsync($"/api/gold/{id}/photos", new { contentType = "image/jpeg", base64 = Jpeg })).StatusCode);
    }
}

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Sangha.Tests;

/// <summary>Cash from the safe to the drawers in the morning, and counted back in the evening before the day can close.</summary>
public sealed class CashTests(CashFixture api) : IClassFixture<CashFixture>
{
    private static decimal Dec(JsonElement e) => decimal.Parse(e.ValueKind == JsonValueKind.String ? e.GetString()! : e.GetRawText(), System.Globalization.CultureInfo.InvariantCulture);
    private static async Task<JsonElement> PositionAsync(HttpClient c) => await (await c.GetAsync("/api/cash/position")).BodyAsync();
    private static JsonElement Drawer(JsonElement pos, string no) => pos.GetProperty("drawers").EnumerateArray().First(d => d.GetProperty("accountNo").GetString() == no);
    private static Dictionary<string, int> Notes(params (string Key, int Count)[] n) => n.ToDictionary(x => x.Key, x => x.Count);

    [Fact]
    public async Task A_day_of_cash_from_the_safe_and_back()
    {
        var cashier = await api.LoginAsync("cashier1");
        var clerk = await api.LoginAsync("clerk1");
        var manager = await api.LoginAsync("manager1");

        var mine = await PositionAsync(cashier);
        var drawerNo = mine.GetProperty("myDrawer").GetString()!;
        Assert.Single(mine.GetProperty("drawers").EnumerateArray());          // a cashier sees only their own drawer
        var start = Dec(Drawer(mine, drawerNo).GetProperty("balance"));

        // Morning: only the manager gives cash, and not more than the safe holds
        Assert.Equal(HttpStatusCode.Forbidden, (await cashier.PostAsJsonAsync("/api/cash/issue", new { drawerAccountNo = drawerNo, amount = "1000", idempotencyKey = Json.Key() })).StatusCode);
        // The safe is stocked (here, a receipt into it; in practice cash drawn from the bank)
        var stocked = await manager.PostAsJsonAsync("/api/vouchers", new
        {
            kind = "RECEIPT", fund = "SAFE", party = "Opening cash", narration = "Cash into the safe",
            lines = new[] { new { glCode = "4503", amount = "50000.00", note = "Test" } }, idempotencyKey = Json.Key(),
        });
        Assert.True(stocked.IsSuccessStatusCode, (await stocked.BodyAsync()).ToString());
        var safe = Dec((await PositionAsync(manager)).GetProperty("safeBalance"));
        Assert.Equal("SAFE_SHORT", (await (await manager.PostAsJsonAsync("/api/cash/issue", new { drawerAccountNo = drawerNo, amount = (safe + 1).ToString(), idempotencyKey = Json.Key() })).BodyAsync()).GetProperty("code").GetString());
        var issued = await (await manager.PostAsJsonAsync("/api/cash/issue", new { drawerAccountNo = drawerNo, amount = "20000", idempotencyKey = Json.Key() })).BodyAsync();
        Assert.True(issued.TryGetProperty("safeBalance", out _), issued.ToString());
        Assert.Equal(safe - 20000, Dec(issued.GetProperty("safeBalance")));

        // The counter takes a deposit
        await cashier.PostAsJsonAsync("/api/accounts/SB-KLD-000001/deposits", new { amount = "1250.50", idempotencyKey = Json.Key() });
        var book = start + 20000 + 1250.50m;
        Assert.Equal(book, Dec(Drawer(await PositionAsync(cashier), drawerNo).GetProperty("balance")));

        // The day cannot close with cash in the drawer
        var blocked = await manager.PostAsync("/api/day/close", null);
        Assert.Equal("CASH_NOT_HANDED_OVER", (await blocked.BodyAsync()).GetProperty("code").GetString());

        // Evening: a count ₹100 short needs a reason
        var fives = (int)Math.Floor((book - 100) / 500);
        var rest = book - 100 - fives * 500;
        var counts = Notes(("N500", fives), ("C1", (int)Math.Floor(rest)));
        var loose = rest - Math.Floor(rest);
        Assert.Equal("REMARKS_REQUIRED", (await (await cashier.PostAsJsonAsync("/api/cash/handovers", new { denominations = counts, looseAmount = loose, remarks = (string?)null })).BodyAsync()).GetProperty("code").GetString());
        var sent = await (await cashier.PostAsJsonAsync("/api/cash/handovers", new { denominations = counts, looseAmount = loose, remarks = "One ₹100 note missing" })).BodyAsync();
        Assert.Equal(-100m, Dec(sent.GetProperty("difference")));
        Assert.Equal("HANDOVER_WAITING", (await (await cashier.PostAsJsonAsync("/api/cash/handovers", new { denominations = counts, looseAmount = loose, remarks = "again" })).BodyAsync()).GetProperty("code").GetString());

        // The manager asks for a recount; the note is found
        Assert.Equal(HttpStatusCode.Forbidden, (await clerk.PostAsJsonAsync($"/api/cash/handovers/{sent.GetProperty("id").GetInt64()}/accept", new { note = "ok" })).StatusCode);
        var back = await (await manager.PostAsJsonAsync($"/api/cash/handovers/{sent.GetProperty("id").GetInt64()}/return", new { note = "Count the ₹100 bundle again" })).BodyAsync();
        Assert.Equal("RETURNED", back.GetProperty("status").GetString());

        // Recount is still ₹20 short; accepted, the shortage waits in suspense
        var counts2 = Notes(("N500", fives), ("N50", 1), ("N20", 1), ("N10", 1), ("C1", (int)Math.Floor(rest)));
        var sent2 = await (await cashier.PostAsJsonAsync("/api/cash/handovers", new { denominations = counts2, looseAmount = loose, remarks = "₹20 short after recount" })).BodyAsync();
        Assert.Equal(-20m, Dec(sent2.GetProperty("difference")));
        var accepted = await (await manager.PostAsJsonAsync($"/api/cash/handovers/{sent2.GetProperty("id").GetInt64()}/accept", new { note = "Recover from cashier" })).BodyAsync();
        Assert.Equal("ACCEPTED", accepted.GetProperty("status").GetString());

        var after = await PositionAsync(manager);
        Assert.Equal(0m, Dec(Drawer(after, drawerNo).GetProperty("balance")));
        Assert.Equal(safe - 20000 + book - 20, Dec(after.GetProperty("safeBalance")));
        var voucher = await (await manager.GetAsync($"/api/vouchers/{accepted.GetProperty("voucherId").GetInt64()}")).BodyAsync();
        var lines = voucher.GetProperty("lines").EnumerateArray().ToList();
        Assert.Contains(lines, l => l.GetProperty("glCode").GetString() == "3705" && Dec(l.GetProperty("debit")) == 20m);

        // Everyone else hands over; then the day closes
        await api.HandOverAllCashAsync();
        Assert.Equal(HttpStatusCode.OK, (await manager.PostAsync("/api/day/close", null)).StatusCode);
    }
}

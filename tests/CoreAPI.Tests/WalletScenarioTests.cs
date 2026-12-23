using System.Text.Json;
using CoreAPI.Application.Features.Records;
using CoreAPI.Tests.Support;
using Microsoft.EntityFrameworkCore;
using static CoreAPI.Tests.Support.TestDb;

namespace CoreAPI.Tests;

/// <summary>Module: Wallet - credit/debit for Account (bank) and Cash, purchases that debit, and the balances from the database.</summary>
public class WalletScenarioTests
{
    private const string Key = "wallet:ledger";

    private static async Task<Dictionary<string, decimal>> BalancesAsync(TestDb t)
    {
        await using var db = t.NewContext();
        var rows = await db.Records.AsNoTracking().Where(r => r.Key == Key).Select(r => r.DataJson).ToListAsync();
        var b = new Dictionary<string, decimal> { ["bank"] = 0, ["cash"] = 0 };
        foreach (var json in rows)
        {
            var e = JsonDocument.Parse(json).RootElement;
            var sign = e.GetProperty("kind").GetString() == "credit" ? 1 : -1;
            b[e.GetProperty("account").GetString()!] += sign * e.GetProperty("amount").GetDecimal();
        }
        return b;
    }

    [Fact]
    public async Task Credit_and_debit_for_account_and_cash_give_the_right_balances()
    {
        using var t = new TestDb(); var uid = t.AddUser();
        async Task Add(string kind, string account, decimal amount, string extra = "") =>
            Assert.True((await t.Records(uid).CreateAsync(new(Key, J($$"""{ "kind":"{{kind}}", "account":"{{account}}", "amount":{{amount}} {{extra}} }""")), default)).IsSuccess);

        await Add("credit", "bank", 10000, ", \"note\":\"Salary\", \"mode\":\"NetBanking\"");
        await Add("debit", "bank", 2500, ", \"source\":\"Manual debit\", \"mode\":\"UPI\"");
        await Add("credit", "cash", 3000, ", \"note\":\"ATM withdrawal\"");
        await Add("debit", "cash", 450.5m, ", \"source\":\"Home > Kitchen > Vegetable\", \"refId\":\"12\"");

        var b = await BalancesAsync(t);
        Assert.Equal(7500m, b["bank"]);
        Assert.Equal(2549.5m, b["cash"]);
    }

    [Theory]
    [InlineData("""{ "kind":"loan", "account":"bank", "amount":5 }""")]       // unknown type
    [InlineData("""{ "kind":"credit", "account":"wallet", "amount":5 }""")]   // unknown account
    [InlineData("""{ "kind":"credit", "account":"bank" }""")]                 // no amount
    [InlineData("""{ "kind":"credit", "account":"bank", "amount":"abc" }""")]
    [InlineData("""{ "kind":"credit", "account":"bank", "amount":-5 }""")]    // negative
    [InlineData("""{ "account":"bank", "amount":5 }""")]                      // no kind
    [InlineData("""{ "kind":"debit", "account":"bank", "amount":5, "mode":"Bitcoin" }""")]
    public async Task Invalid_ledger_lines_are_rejected_and_not_stored(string json)
    {
        using var t = new TestDb(); var uid = t.AddUser();
        Assert.False((await t.Records(uid).CreateAsync(new(Key, J(json)), default)).IsSuccess);
        await using var db = t.NewContext();
        Assert.Equal(0, await db.Records.CountAsync());
    }

    [Fact]
    public async Task Deleting_a_ledger_line_changes_the_balance()
    {
        using var t = new TestDb(); var uid = t.AddUser();
        var id = (await t.Records(uid).CreateAsync(new(Key, J("""{ "kind":"credit", "account":"cash", "amount":500 }""")), default)).Value!.Id;
        Assert.Equal(500m, (await BalancesAsync(t))["cash"]);
        await t.Records(uid).DeleteAsync(id, default);
        Assert.Equal(0m, (await BalancesAsync(t))["cash"]);
    }

    [Fact]
    public async Task Editing_a_ledger_line_changes_the_balance()
    {
        using var t = new TestDb(); var uid = t.AddUser();
        var id = (await t.Records(uid).CreateAsync(new(Key, J("""{ "kind":"debit", "account":"bank", "amount":100, "refId":"7" }""")), default)).Value!.Id;
        await t.Records(uid).UpdateAsync(id, new(J("""{ "kind":"debit", "account":"bank", "amount":250, "refId":"7" }""")), default);
        Assert.Equal(-250m, (await BalancesAsync(t))["bank"]);
    }

    [Fact]
    public async Task Two_users_have_separate_wallets()
    {
        using var t = new TestDb();
        var a = t.AddUser("9876543210", "a@x.com"); var b = t.AddUser("9123456780", "b@x.com");
        await t.Records(a).CreateAsync(new(Key, J("""{ "kind":"credit", "account":"bank", "amount":900 }""")), default);
        Assert.Empty((await t.Records(b).ListAsync(Key, default)).Value!);
    }

    [Fact]
    public async Task Shopping_order_is_stored_with_date_time_and_payment_mode()
    {
        using var t = new TestDb(); var uid = t.AddUser();
        var r = await t.Records(uid).CreateAsync(new("shopping:orders", J("""
            { "category":"Groceries", "provider":"Milk", "source":"Blinkit", "buyDate":"2026-12-22T06:40", "amount":60, "status":"Delivered", "mode":"UPI" }
            """)), default);
        Assert.True(r.IsSuccess);
        Assert.Contains("2026-12-22T06:40", r.Value!.Data.Value);
    }

    [Fact]
    public async Task FASTag_entry_is_stored_for_the_car()
    {
        using var t = new TestDb(); var uid = t.AddUser();
        var r = await t.Records(uid).CreateAsync(new("vehicle:four-wheeler:fastag", J("""
            { "entry":"Recharge", "provider":"HDFC Bank", "number":"FT123456", "tollDate":"2026-12-22T10:00", "amount":500, "mode":"UPI" }
            """)), default);
        Assert.True(r.IsSuccess, r.Error?.Message);
    }
}

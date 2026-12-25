using CoreAPI.Tests.Support;
using Microsoft.EntityFrameworkCore;
using static CoreAPI.Tests.Support.TestDb;

namespace CoreAPI.Tests;

/// <summary>
/// Database transactions: a delete or update that also has to give wallet money back is all-or-nothing. A trigger makes the
/// database refuse to delete ledger lines; the whole operation must then roll back and leave every row as it was.
/// (SQLite triggers; skipped when the suite runs against SQL Server.)
/// </summary>
public class TransactionTests
{
    private const string Veg = """{ "provider":"Tomato", "number":"Mandi", "buyDate":"2026-12-22T09:00", "quantity":2, "unit":"kg", "amount":80, "mode":"{0}" }""";
    private static bool OnSqlServer => Environment.GetEnvironmentVariable("EXPENCES_TEST_SQLSERVER") is not null;

    private static void LockLedger(TestDb t)
    {
        using var db = t.NewContext();
        db.Database.ExecuteSqlRaw("""CREATE TRIGGER lock_ledger BEFORE DELETE ON Records WHEN OLD."Key" = 'wallet:ledger' BEGIN SELECT RAISE(ABORT, 'ledger locked'); END;""");
    }

    private static async Task<int> Debit(TestDb t, int uid, int purchase) =>
        (await t.Records(uid).CreateAsync(new("wallet:ledger", J($$"""{ "kind":"debit", "account":"bank", "amount":80, "refId":"{{purchase}}" }""")), default)).Value!.Id;

    private static async Task<List<string>> Rows(TestDb t) { await using var db = t.NewContext(); return await db.Records.OrderBy(r => r.Id).Select(r => r.Key).ToListAsync(); }

    [Fact]
    public async Task Deleting_a_purchase_is_rolled_back_when_the_refund_fails()
    {
        if (OnSqlServer) return;
        using var t = new TestDb(); var uid = t.AddUser();
        var purchase = (await t.Records(uid).CreateAsync(new("home:vegetable", J(Veg.Replace("{0}", "UPI"))), default)).Value!.Id;
        await Debit(t, uid, purchase);
        LockLedger(t);

        await Assert.ThrowsAnyAsync<Exception>(() => t.Records(uid).DeleteAsync(purchase, default));

        Assert.Equal(["home:vegetable", "wallet:ledger"], await Rows(t));   // nothing was deleted: not even the purchase
    }

    [Fact]
    public async Task Deleting_an_item_is_rolled_back_when_the_refund_fails()
    {
        if (OnSqlServer) return;
        using var t = new TestDb(); var uid = t.AddUser();
        var car = (await t.Items(uid).CreateAsync(new("vehicle", "Car", null, null, null), default)).Value!.Id;
        var fuel = (await t.Records(uid).CreateAsync(new($"vehicle:{car}:fastag", J("""{ "entry":"Recharge", "provider":"HDFC", "number":"FT1", "tollDate":"2026-12-22T10:00", "amount":500, "mode":"UPI" }""")), default)).Value!.Id;
        await Debit(t, uid, fuel);
        LockLedger(t);

        await Assert.ThrowsAnyAsync<Exception>(() => t.Items(uid).DeleteAsync("vehicle", car, default));

        await using var db = t.NewContext();
        Assert.Equal(1, await db.Items.CountAsync());                       // the item is still there
        Assert.Equal([$"vehicle:{car}:fastag", "wallet:ledger"], await Rows(t));
    }

    [Fact]
    public async Task Updating_a_purchase_is_rolled_back_when_the_refund_fails()
    {
        if (OnSqlServer) return;
        using var t = new TestDb(); var uid = t.AddUser();
        var purchase = (await t.Records(uid).CreateAsync(new("home:vegetable", J(Veg.Replace("{0}", "UPI"))), default)).Value!.Id;
        await Debit(t, uid, purchase);
        LockLedger(t);

        // Credit Card no longer comes out of a balance, so the debit must go; it cannot, so the edit must not stick either.
        await Assert.ThrowsAnyAsync<Exception>(() => t.Records(uid).UpdateAsync(purchase, new(J(Veg.Replace("{0}", "Credit Card"))), default));

        await using var db = t.NewContext();
        Assert.Contains("\"mode\":\"UPI\"", (await db.Records.AsNoTracking().SingleAsync(r => r.Id == purchase)).DataJson);
        Assert.Equal(2, await db.Records.CountAsync());
    }

    [Fact]
    public async Task Clearing_a_form_is_rolled_back_when_the_refund_fails()
    {
        if (OnSqlServer) return;
        using var t = new TestDb(); var uid = t.AddUser();
        var purchase = (await t.Records(uid).CreateAsync(new("home:vegetable", J(Veg.Replace("{0}", "UPI"))), default)).Value!.Id;
        await Debit(t, uid, purchase);
        LockLedger(t);

        await Assert.ThrowsAnyAsync<Exception>(() => t.Records(uid).DeleteByKeyAsync("home:vegetable", default));

        Assert.Equal(["home:vegetable", "wallet:ledger"], await Rows(t));
    }

    [Fact]
    public async Task When_nothing_fails_the_purchase_and_its_debit_go_together()
    {
        using var t = new TestDb(); var uid = t.AddUser();
        var other = t.AddUser("9000000001", "o@b.com");
        var purchase = (await t.Records(uid).CreateAsync(new("home:vegetable", J(Veg.Replace("{0}", "UPI"))), default)).Value!.Id;
        await Debit(t, uid, purchase);
        // someone else's ledger line with the same refId text must survive
        await t.Records(other).CreateAsync(new("wallet:ledger", J($$"""{ "kind":"debit", "account":"bank", "amount":80, "refId":"{{purchase}}" }""")), default);

        Assert.True((await t.Records(uid).DeleteAsync(purchase, default)).IsSuccess);

        await using var db = t.NewContext();
        Assert.Equal([other], await db.Records.Select(r => r.UserId).ToListAsync());
    }
}

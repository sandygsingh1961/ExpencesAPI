using CoreAPI.Application.Features.Records;
using CoreAPI.Tests.Support;
using Microsoft.EntityFrameworkCore;
using static CoreAPI.Tests.Support.TestDb;

namespace CoreAPI.Tests;

/// <summary>The money goes back when a purchase is edited so that it no longer comes out of a balance, and stays when it still does.</summary>
public class WalletRefundOnUpdateTests
{
    private const string Veg = """{ "provider":"Tomato", "number":"Mandi", "buyDate":"2026-12-22T09:00", "quantity":2, "unit":"kg", "amount":80, "mode":"{0}" }""";

    private static async Task<(TestDb t, int uid, int purchase)> PurchaseWithDebit(string mode)
    {
        var t = new TestDb(); var uid = t.AddUser();
        var purchase = (await t.Records(uid).CreateAsync(new("home:vegetable", J(Veg.Replace("{0}", mode))), default)).Value!.Id;
        await t.Records(uid).CreateAsync(new("wallet:ledger", J($$"""{ "kind":"debit", "account":"bank", "amount":80, "refId":"{{purchase}}" }""")), default);
        return (t, uid, purchase);
    }

    private static Task<int> Debits(TestDb t) { using var db = t.NewContext(); return db.Records.CountAsync(r => r.Key == "wallet:ledger"); }

    [Fact]
    public async Task Changing_the_mode_to_Credit_Card_gives_the_money_back()
    {
        var (t, uid, purchase) = await PurchaseWithDebit("UPI");
        using (t)
        {
            Assert.True((await t.Records(uid).UpdateAsync(purchase, new(J(Veg.Replace("{0}", "Credit Card"))), default)).IsSuccess);
            Assert.Equal(0, await Debits(t));
        }
    }

    [Fact]
    public async Task Marking_a_bill_Pending_gives_the_money_back()
    {
        const string Bill = """{ "provider":"MSEB", "number":"C-1", "period":"2026-12", "amount":900, "expiry":"2026-12-30T00:00", "payment":"{0}", "mode":"UPI" }""";
        using var t = new TestDb(); var uid = t.AddUser();
        var bill = (await t.Records(uid).CreateAsync(new("home:electric", J(Bill.Replace("{0}", "Paid"))), default)).Value!.Id;
        await t.Records(uid).CreateAsync(new("wallet:ledger", J($$"""{ "kind":"debit", "account":"bank", "amount":900, "refId":"{{bill}}" }""")), default);

        Assert.True((await t.Records(uid).UpdateAsync(bill, new(J(Bill.Replace("{0}", "Pending"))), default)).IsSuccess);
        Assert.Equal(0, await Debits(t));
    }

    [Fact]
    public async Task An_edit_that_still_qualifies_keeps_the_debit()
    {
        var (t, uid, purchase) = await PurchaseWithDebit("UPI");
        using (t)
        {
            Assert.True((await t.Records(uid).UpdateAsync(purchase, new(J(Veg.Replace("{0}", "NetBanking"))), default)).IsSuccess);
            Assert.Equal(1, await Debits(t));
        }
    }
}

using System.Text.Json;
using CoreAPI.Application.Features.Records;
using CoreAPI.Tests.Support;
using Microsoft.EntityFrameworkCore;
using static CoreAPI.Tests.Support.TestDb;

namespace CoreAPI.Tests;

/// <summary>
/// Rules the React app enforces (or relies on) that the API should also enforce, because anyone can call the API
/// directly. Each test states the rule; a failing test is a validation / integrity gap in the named module.
/// </summary>
public class ServerSideRuleGapTests
{
    private const string Maid = """{ "provider":"Sita", "number":"9876543210", "aadhaar":"{0}", "period":"2026-12", "amount":6000, "payment":"Paid" }""";
    private const string Veg = """{ "provider":"{0}", "number":"Mandi", "buyDate":"2026-12-22T09:00", "quantity":2, "unit":"kg", "amount":80, "mode":"{1}" {2} }""";

    private static async Task<bool> Saves(TestDb t, int uid, string key, string json) =>
        (await t.Records(uid).CreateAsync(new(key, J(json)), default)).IsSuccess;

    [Theory]
    [InlineData("abc")]
    [InlineData("12345")]
    [InlineData("1234567890123")]
    public async Task Services_Maid_Aadhaar_must_be_exactly_12_digits(string aadhaar)
    {
        using var t = new TestDb(); var uid = t.AddUser();
        Assert.False(await Saves(t, uid, "home:maid", Maid.Replace("{0}", aadhaar)), $"Aadhaar '{aadhaar}' was stored");
    }

    [Theory]
    [InlineData("abc")]
    [InlineData("12345")]
    public async Task Services_Cook_Aadhaar_must_be_exactly_12_digits(string aadhaar)
    {
        using var t = new TestDb(); var uid = t.AddUser();
        Assert.False(await Saves(t, uid, "home:cook", Maid.Replace("{0}", aadhaar)), $"Aadhaar '{aadhaar}' was stored");
    }

    [Theory]
    [InlineData("A")]                          // fewer than 2 characters
    [InlineData("<script>alert(1)</script>")]  // characters other than letters, digits, space , /
    [InlineData("Rice & Dal")]
    public async Task Kitchen_Item_name_must_be_2_to_15_characters_of_letters_digits_space_comma_slash(string item)
    {
        using var t = new TestDb(); var uid = t.AddUser();
        var json = Veg.Replace("{0}", item).Replace("{1}", "UPI").Replace("{2}", "");
        Assert.False(await Saves(t, uid, "home:vegetable", json), $"Item '{item}' was stored");
    }

    [Fact]
    public async Task Text_fields_are_limited_to_15_characters()
    {
        using var t = new TestDb(); var uid = t.AddUser();
        var json = Veg.Replace("{0}", "Sixteen chars ok?").Replace("{1}", "UPI").Replace("{2}", "");
        Assert.False(await Saves(t, uid, "home:vegetable", json), "A 17 character Item was stored (the app allows 15)");
    }

    [Fact]
    public async Task Payment_screenshot_is_not_accepted_when_the_payment_mode_is_Cash()
    {
        using var t = new TestDb(); var uid = t.AddUser();
        var json = Veg.Replace("{0}", "Tomato").Replace("{1}", "Cash").Replace("{2}", $", \"document\":\"{Png}\"");
        Assert.False(await Saves(t, uid, "home:vegetable", json), "A payment screenshot was stored for a Cash payment");
    }

    [Fact]
    public async Task Wallet_ledger_amount_must_be_greater_than_zero()
    {
        using var t = new TestDb(); var uid = t.AddUser();
        Assert.False(await Saves(t, uid, "wallet:ledger", """{ "kind":"credit", "account":"cash", "amount":0 }"""), "A 0 amount ledger line was stored");
    }

    [Fact]
    public async Task Wallet_one_purchase_can_have_only_one_debit_line()
    {
        using var t = new TestDb(); var uid = t.AddUser();
        const string line = """{ "kind":"debit", "account":"bank", "amount":80, "refId":"5", "source":"Home > Kitchen" }""";
        Assert.True(await Saves(t, uid, "wallet:ledger", line));
        Assert.False(await Saves(t, uid, "wallet:ledger", line), "The same purchase (refId 5) was debited twice");
    }

    [Fact]
    public async Task Wallet_deleting_a_purchase_gives_the_money_back_on_the_server_side()
    {
        using var t = new TestDb(); var uid = t.AddUser();
        var purchase = (await t.Records(uid).CreateAsync(new("home:vegetable", J(Veg.Replace("{0}", "Tomato").Replace("{1}", "UPI").Replace("{2}", ""))), default)).Value!.Id;
        await t.Records(uid).CreateAsync(new("wallet:ledger", J($$"""{ "kind":"debit", "account":"bank", "amount":80, "refId":"{{purchase}}" }""")), default);

        await t.Records(uid).DeleteAsync(purchase, default);

        await using var db = t.NewContext();
        Assert.True(await db.Records.CountAsync(r => r.Key == "wallet:ledger") == 0,
            "The purchase was deleted but its wallet debit is still there (the refund depends on the browser making a second call)");
    }

    [Fact]
    public async Task Wallet_deleting_a_vehicle_item_removes_wallet_debits_of_its_purchases()
    {
        using var t = new TestDb(); var uid = t.AddUser();
        var car = (await t.Items(uid).CreateAsync(new("vehicle", "Car", null, null, null), default)).Value!.Id;
        var fuel = (await t.Records(uid).CreateAsync(new($"vehicle:{car}:fastag", J("""{ "entry":"Recharge", "provider":"HDFC", "number":"FT1", "tollDate":"2026-12-22T10:00", "amount":500, "mode":"UPI" }""")), default)).Value!.Id;
        await t.Records(uid).CreateAsync(new("wallet:ledger", J($$"""{ "kind":"debit", "account":"bank", "amount":500, "refId":"{{fuel}}" }""")), default);

        await t.Items(uid).DeleteAsync("vehicle", car, default);

        await using var db = t.NewContext();
        Assert.True(await db.Records.CountAsync(r => r.Key == "wallet:ledger") == 0,
            "The vehicle and its records were deleted but the wallet debit of its purchase remains");
    }
}

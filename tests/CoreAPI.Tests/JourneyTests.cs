using CoreAPI.Application.Common;
using CoreAPI.Application.Features.Auth;
using CoreAPI.Tests.Support;
using Microsoft.EntityFrameworkCore;
using static CoreAPI.Tests.Support.TestDb;

namespace CoreAPI.Tests;

/// <summary>
/// One user's whole journey through every module, reading the database back after each step:
/// register with an OTP, add a vehicle, save purchases, pay from the wallet, edit, upload and fetch a bill image,
/// then delete everything and check that nothing is left behind (and that a second user never saw any of it).
/// </summary>
public class JourneyTests
{
    [Fact]
    public async Task A_users_journey_through_every_module_leaves_the_database_clean()
    {
        using var t = new TestDb();

        // 1. Register: OTP row, then the user and its default items
        Assert.True((await t.Auth().SendOtpAsync(new OtpRequest("9876543210", "register", "sita@example.com"), default)).IsSuccess);
        await using (var db = t.NewContext()) Assert.Equal(1, await db.OtpCodes.CountAsync(c => c.Used == false));
        Assert.True((await t.Auth().RegisterAsync(new RegisterRequest("Sita", "9876543210", "sita@example.com", t.Sender.LastOtp), default)).IsSuccess);
        int uid; await using (var db = t.NewContext()) { uid = await db.Users.Select(u => u.Id).SingleAsync(); Assert.Equal(0, await db.OtpCodes.CountAsync(c => c.Used == false)); }

        // 2. A stranger registers too, so isolation is checked at every step
        var stranger = t.AddUser("9000000002", "x@example.com");

        // 3. Add a vehicle and save a FASTag recharge paid by UPI
        var car = (await t.Items(uid).CreateAsync(new("vehicle", "Swift", null, null, null), default)).Value!.Id;
        var fuel = await t.Records(uid).CreateAsync(new($"vehicle:{car}:fastag", J("""{ "entry":"Recharge", "provider":"HDFC", "number":"FT1", "tollDate":"2026-12-22T10:00", "amount":500, "mode":"UPI" }""")), default);
        Assert.True(fuel.IsSuccess);

        // 4. Server-side validation: bad input is refused and nothing is written
        var before = await Count(t);
        Assert.False((await t.Records(uid).CreateAsync(new($"vehicle:{car}:fastag", J("""{ "entry":"Recharge", "provider":"H", "number":"FT1", "tollDate":"2026-12-22T10:00", "amount":0, "mode":"UPI" }""")), default)).IsSuccess);
        Assert.Equal(before, await Count(t));

        // 5. Wallet: money in, the purchase debited once (a repeat is refused)
        Assert.True((await t.Records(uid).CreateAsync(new("wallet:ledger", J("""{ "kind":"credit", "account":"bank", "amount":2000, "note":"Salary" }""")), default)).IsSuccess);
        var debit = $$"""{ "kind":"debit", "account":"bank", "amount":500, "refId":"{{fuel.Value!.Id}}" }""";
        Assert.True((await t.Records(uid).CreateAsync(new("wallet:ledger", J(debit)), default)).IsSuccess);
        Assert.Equal(ErrorType.Conflict, (await t.Records(uid).CreateAsync(new("wallet:ledger", J(debit)), default)).Error!.Type);
        Assert.Equal(2, await Ledger(t));

        // 6. Edit: still UPI keeps the debit; Credit Card refunds it
        Assert.True((await t.Records(uid).UpdateAsync(fuel.Value.Id, new(J("""{ "entry":"Recharge", "provider":"HDFC", "number":"FT1", "tollDate":"2026-12-22T10:00", "amount":600, "mode":"NetBanking" }""")), default)).IsSuccess);
        Assert.Equal(2, await Ledger(t));
        Assert.True((await t.Records(uid).UpdateAsync(fuel.Value.Id, new(J("""{ "entry":"Recharge", "provider":"HDFC", "number":"FT1", "tollDate":"2026-12-22T10:00", "amount":600, "mode":"Credit Card" }""")), default)).IsSuccess);
        Assert.Equal(1, await Ledger(t));

        // 7. Upload a bill image and fetch its link; the stranger cannot
        var up = (await t.Uploads(uid).UploadAsync(new MemoryStream(PngBytes), "bill.png", PngBytes.Length, default)).Value!;
        Assert.True((await t.Uploads(uid).GetAsync(up.Id, default)).IsSuccess);
        Assert.False((await t.Uploads(stranger).GetAsync(up.Id, default)).IsSuccess);
        Assert.Empty(await t.Records(stranger).ListAsync($"vehicle:{car}:fastag", default) is { IsSuccess: true } l ? l.Value! : []);

        // 8. Delete the image, the vehicle (with its records) and what is left of the ledger
        Assert.True((await t.Uploads(uid).DeleteAsync(up.Id, default)).IsSuccess);
        Assert.True((await t.Items(uid).DeleteAsync("vehicle", car, default)).IsSuccess);
        Assert.True((await t.Records(uid).DeleteByKeyAsync("wallet:ledger", default)).IsSuccess);

        await using var end = t.NewContext();
        Assert.Equal(0, await end.Records.CountAsync(r => r.UserId == uid));
        Assert.Equal(0, await end.Uploads.CountAsync());
        Assert.Empty(t.Storage.Files);
        Assert.Equal(0, await end.Items.CountAsync(i => i.UserId == uid && i.Menu == "vehicle" && i.Slug == car));
    }

    private static async Task<int> Count(TestDb t) { await using var db = t.NewContext(); return await db.Records.CountAsync(); }
    private static async Task<int> Ledger(TestDb t) { await using var db = t.NewContext(); return await db.Records.CountAsync(r => r.Key == "wallet:ledger"); }
}

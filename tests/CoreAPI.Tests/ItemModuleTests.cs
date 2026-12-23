using CoreAPI.Application.Common;
using CoreAPI.Application.Features.Items;
using CoreAPI.Application.Features.Records;
using CoreAPI.Domain.Entities;
using CoreAPI.Tests.Support;
using Microsoft.EntityFrameworkCore;
using static CoreAPI.Tests.Support.TestDb;

namespace CoreAPI.Tests;

/// <summary>Module: Items (vehicles, flats, family members, children) - insert, update, delete (with records), validation.</summary>
public class ItemModuleTests
{
    private static CreateItemRequest New(string menu = "vehicle", string name = "My Car", string? icon = "🚗", string? image = null, Dictionary<string, string>? d = null) =>
        new(menu, name, icon, image, d ?? new() { ["registration"] = "MH12AB1234" });

    [Fact]
    public async Task Create_stores_the_item_for_the_user_with_a_generated_slug()
    {
        using var t = new TestDb(); var uid = t.AddUser();
        var r = await t.Items(uid).CreateAsync(New(), default);
        Assert.True(r.IsSuccess);
        await using var db = t.NewContext();
        var row = await db.Items.AsNoTracking().SingleAsync();
        Assert.Equal((uid, "vehicle", "My Car", "🚗"), (row.UserId, row.Menu, row.Name, row.Icon));
        Assert.StartsWith("i-", row.Slug);
        Assert.Contains("MH12AB1234", row.DetailsJson);
        Assert.Equal(r.Value!.Id, row.Slug);
    }

    [Theory]
    [InlineData("home")]          // has no items
    [InlineData("nope")]
    [InlineData("wallet")]
    public async Task Create_in_a_menu_without_items_is_rejected(string menu)
    {
        using var t = new TestDb(); var uid = t.AddUser();
        Assert.False((await t.Items(uid).CreateAsync(New(menu), default)).IsSuccess);
        await using var db = t.NewContext();
        Assert.Equal(0, await db.Items.CountAsync());
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("A\u0001B")]
    public async Task Create_with_a_bad_name_is_rejected(string name)
    {
        using var t = new TestDb(); var uid = t.AddUser();
        var r = await t.Items(uid).CreateAsync(New(name: name), default);
        Assert.False(r.IsSuccess);
    }

    [Fact]
    public async Task Create_rejects_too_long_name_unsafe_icon_bad_image_and_bad_details()
    {
        using var t = new TestDb(); var uid = t.AddUser();
        Assert.False((await t.Items(uid).CreateAsync(New(name: new string('x', 61)), default)).IsSuccess);
        Assert.False((await t.Items(uid).CreateAsync(New(icon: "<b>"), default)).IsSuccess);
        Assert.False((await t.Items(uid).CreateAsync(New(image: "data:text/html;base64,AAAA"), default)).IsSuccess);
        Assert.False((await t.Items(uid).CreateAsync(New(d: new() { ["bad key!"] = "x" }), default)).IsSuccess);
        Assert.False((await t.Items(uid).CreateAsync(New(d: new() { ["ok"] = new string('x', 101) }), default)).IsSuccess);
        Assert.True((await t.Items(uid).CreateAsync(New(image: Png), default)).IsSuccess);
        await using var db = t.NewContext();
        Assert.Equal(1, await db.Items.CountAsync());
    }

    [Fact]
    public async Task Item_limit_per_menu_is_enforced()
    {
        using var t = new TestDb(); var uid = t.AddUser();
        await using (var db = t.NewContext())
        {
            db.Items.AddRange(Enumerable.Range(0, 50).Select(i => new Item { UserId = uid, Menu = "vehicle", Slug = $"s{i}", Name = "x" }));
            await db.SaveChangesAsync();
        }
        Assert.Equal(ErrorType.Conflict, (await t.Items(uid).CreateAsync(New(), default)).Error!.Type);
    }

    [Fact]
    public async Task List_returns_only_my_items_of_that_menu()
    {
        using var t = new TestDb();
        var a = t.AddUser("9876543210", "a@x.com"); var b = t.AddUser("9123456780", "b@x.com");
        await t.Items(a).CreateAsync(New(), default);
        await t.Items(a).CreateAsync(New("medical", "Mom"), default);
        await t.Items(b).CreateAsync(New(name: "Bob car"), default);
        var mine = (await t.Items(a).ListAsync("vehicle", default)).Value!;
        Assert.Equal(["My Car"], mine.Select(i => i.Name));
        Assert.False((await t.Items(a).ListAsync("home", default)).IsSuccess);
    }

    [Fact]
    public async Task Update_changes_name_icon_image_details_and_empty_image_clears_it()
    {
        using var t = new TestDb(); var uid = t.AddUser();
        var id = (await t.Items(uid).CreateAsync(New(image: Png), default)).Value!.Id;
        var r = await t.Items(uid).UpdateAsync("vehicle", id, new("Bike", "🏍️", null, new() { ["registration"] = "KA01" }), default);
        Assert.True(r.IsSuccess);
        await using (var db = t.NewContext())
        {
            var row = await db.Items.AsNoTracking().SingleAsync();
            Assert.Equal(("Bike", "🏍️"), (row.Name, row.Icon));
            Assert.Contains("KA01", row.DetailsJson);
            Assert.NotNull(row.Image);                       // image untouched when not sent
        }
        await t.Items(uid).UpdateAsync("vehicle", id, new(null, null, "", null), default);
        await using var db2 = t.NewContext();
        Assert.Null((await db2.Items.AsNoTracking().SingleAsync()).Image);
    }

    [Fact]
    public async Task Update_with_bad_data_or_other_users_item_changes_nothing()
    {
        using var t = new TestDb();
        var a = t.AddUser("9876543210", "a@x.com"); var b = t.AddUser("9123456780", "b@x.com");
        var id = (await t.Items(a).CreateAsync(New(), default)).Value!.Id;
        Assert.False((await t.Items(a).UpdateAsync("vehicle", id, new("  ", null, null, null), default)).IsSuccess);
        Assert.Equal(ErrorType.NotFound, (await t.Items(b).UpdateAsync("vehicle", id, new("Hacked", null, null, null), default)).Error!.Type);
        Assert.Equal(ErrorType.NotFound, (await t.Items(a).UpdateAsync("vehicle", "i-missing", new("X", null, null, null), default)).Error!.Type);
        await using var db = t.NewContext();
        Assert.Equal("My Car", (await db.Items.AsNoTracking().SingleAsync()).Name);
    }

    [Fact]
    public async Task Delete_removes_the_item_and_all_its_records_only()
    {
        using var t = new TestDb(); var uid = t.AddUser();
        var car = (await t.Items(uid).CreateAsync(New(), default)).Value!.Id;
        var bike = (await t.Items(uid).CreateAsync(New(name: "Bike"), default)).Value!.Id;
        var petrol = """{ "km":100, "amount":500, "liters":5 }""";
        await t.Records(uid).CreateAsync(new($"vehicle:{car}:petrol", J(petrol)), default);
        await t.Records(uid).CreateAsync(new($"vehicle:{car}:petrol", J(petrol)), default);
        await t.Records(uid).CreateAsync(new($"vehicle:{bike}:petrol", J(petrol)), default);
        await t.Records(uid).CreateAsync(new("home:vegetable", J("""{ "provider":"Tomato", "number":"Mandi", "buyDate":"2026-12-22", "quantity":1, "unit":"kg", "amount":5 }""")), default);

        Assert.True((await t.Items(uid).DeleteAsync("vehicle", car, default)).IsSuccess);

        await using var db = t.NewContext();
        Assert.Equal([bike], await db.Items.Select(i => i.Slug).ToListAsync());
        Assert.Equal(2, await db.Records.CountAsync());                       // bike's record + the home record survive
        Assert.DoesNotContain(await db.Records.Select(r => r.Key).ToListAsync(), k => k.StartsWith($"vehicle:{car}:"));
    }

    [Fact]
    public async Task Delete_of_a_missing_or_foreign_item_is_NotFound_and_deletes_nothing()
    {
        using var t = new TestDb();
        var a = t.AddUser("9876543210", "a@x.com"); var b = t.AddUser("9123456780", "b@x.com");
        var id = (await t.Items(a).CreateAsync(New(), default)).Value!.Id;
        await t.Records(a).CreateAsync(new($"vehicle:{id}:petrol", J("""{ "km":1, "amount":1, "liters":1 }""")), default);
        Assert.Equal(ErrorType.NotFound, (await t.Items(b).DeleteAsync("vehicle", id, default)).Error!.Type);
        Assert.Equal(ErrorType.NotFound, (await t.Items(a).DeleteAsync("vehicle", "i-none", default)).Error!.Type);
        await using var db = t.NewContext();
        Assert.Equal((1, 1), (await db.Items.CountAsync(), await db.Records.CountAsync()));
    }

    [Fact]
    public async Task Same_slug_twice_for_one_user_is_blocked_by_the_database()
    {
        using var t = new TestDb(); var uid = t.AddUser();
        await using var db = t.NewContext();
        db.Items.Add(new Item { UserId = uid, Menu = "vehicle", Slug = "dup", Name = "a" });
        db.Items.Add(new Item { UserId = uid, Menu = "vehicle", Slug = "dup", Name = "b" });
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }
}

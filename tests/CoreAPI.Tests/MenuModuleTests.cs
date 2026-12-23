using CoreAPI.Application.Common;
using CoreAPI.Application.Features.Menus;
using CoreAPI.Tests.Support;
using Microsoft.EntityFrameworkCore;
using static CoreAPI.Tests.Support.TestDb;

namespace CoreAPI.Tests;

/// <summary>Module: Menus - custom menus and renames/hides of built-in menus and sections.</summary>
public class MenuModuleTests
{
    [Fact]
    public async Task Create_custom_menu_is_stored()
    {
        using var t = new TestDb(); var uid = t.AddUser();
        var r = await t.Menus(uid).CreateAsync(new("custom-1001", "Pets", "🐶"), default);
        Assert.True(r.IsSuccess);
        await using var db = t.NewContext();
        var row = await db.Menus.AsNoTracking().SingleAsync();
        Assert.Equal((uid, "custom-1001", "Pets", "🐶", false), (row.UserId, row.MenuKey, row.Name, row.Icon, row.Hidden));
    }

    [Fact]
    public async Task Create_without_an_id_generates_a_custom_id()
    {
        using var t = new TestDb(); var uid = t.AddUser();
        var r = await t.Menus(uid).CreateAsync(new(null, "Gym", "💪"), default);
        Assert.StartsWith("custom-", r.Value!.Id);
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("This name is much longer than thirty characters")]
    public async Task Create_with_a_bad_name_is_rejected(string name)
    {
        using var t = new TestDb(); var uid = t.AddUser();
        Assert.False((await t.Menus(uid).CreateAsync(new("custom-1", name, null), default)).IsSuccess);
        await using var db = t.NewContext();
        Assert.Equal(0, await db.Menus.CountAsync());
    }

    [Fact]
    public async Task Duplicate_names_and_ids_and_built_in_names_are_rejected()
    {
        using var t = new TestDb(); var uid = t.AddUser();
        await t.Menus(uid).CreateAsync(new("custom-1", "Pets", null), default);
        Assert.False((await t.Menus(uid).CreateAsync(new("custom-2", "pets", null), default)).IsSuccess);   // same name, any case
        Assert.Equal(ErrorType.Conflict, (await t.Menus(uid).CreateAsync(new("custom-1", "Other", null), default)).Error!.Type); // same id
        Assert.False((await t.Menus(uid).CreateAsync(new("custom-3", "Travel", null), default)).IsSuccess);  // built-in name
        Assert.False((await t.Menus(uid).CreateAsync(new("custom-4", "X", "<b>"), default)).IsSuccess);      // unsafe icon
        await using var db = t.NewContext();
        Assert.Equal(1, await db.Menus.CountAsync());
    }

    [Fact]
    public async Task Two_users_can_use_the_same_custom_name()
    {
        using var t = new TestDb();
        var a = t.AddUser("9876543210", "a@x.com"); var b = t.AddUser("9123456780", "b@x.com");
        Assert.True((await t.Menus(a).CreateAsync(new("custom-1", "Pets", null), default)).IsSuccess);
        Assert.True((await t.Menus(b).CreateAsync(new("custom-1", "Pets", null), default)).IsSuccess);
    }

    [Fact]
    public async Task Rename_a_custom_menu_updates_the_row_and_missing_one_is_NotFound()
    {
        using var t = new TestDb(); var uid = t.AddUser();
        await t.Menus(uid).CreateAsync(new("custom-1", "Pets", null), default);
        Assert.True((await t.Menus(uid).UpdateAsync("custom-1", new("Animals", "🐾", null), default)).IsSuccess);
        Assert.Equal(ErrorType.NotFound, (await t.Menus(uid).UpdateAsync("custom-99", new("X", null, null), default)).Error!.Type);
        await using var db = t.NewContext();
        Assert.Equal("Animals", (await db.Menus.AsNoTracking().SingleAsync()).Name);
    }

    [Fact]
    public async Task Renaming_or_hiding_a_built_in_menu_creates_then_updates_one_override_row()
    {
        using var t = new TestDb(); var uid = t.AddUser();
        Assert.True((await t.Menus(uid).UpdateAsync("home", new("My Home", "🏡", null), default)).IsSuccess);
        Assert.True((await t.Menus(uid).UpdateAsync("home", new("My Home", "🏡", true), default)).IsSuccess);
        await using var db = t.NewContext();
        var row = await db.Menus.AsNoTracking().SingleAsync();
        Assert.Equal(("home", "My Home", true), (row.MenuKey, row.Name, row.Hidden));
    }

    [Fact]
    public async Task List_returns_only_my_menus()
    {
        using var t = new TestDb();
        var a = t.AddUser("9876543210", "a@x.com"); var b = t.AddUser("9123456780", "b@x.com");
        await t.Menus(a).CreateAsync(new("custom-1", "Pets", null), default);
        await t.Menus(b).CreateAsync(new("custom-2", "Gym", null), default);
        Assert.Equal(["Pets"], (await t.Menus(a).ListAsync(default)).Value!.Select(m => m.Name));
    }

    [Fact]
    public async Task Delete_custom_menu_removes_it_and_its_records_and_nothing_else()
    {
        using var t = new TestDb(); var uid = t.AddUser();
        await t.Menus(uid).CreateAsync(new("custom-1", "Pets", null), default);
        await t.Menus(uid).CreateAsync(new("custom-2", "Gym", null), default);
        await t.Records(uid).CreateAsync(new("custom-1", J("""{ "text":"Food", "amount":50 }""")), default);
        await t.Records(uid).CreateAsync(new("custom-2", J("""{ "text":"Fees", "amount":900 }""")), default);

        Assert.True((await t.Menus(uid).DeleteAsync("custom-1", default)).IsSuccess);
        await using var db = t.NewContext();
        Assert.Equal(["custom-2"], await db.Menus.Select(m => m.MenuKey).ToListAsync());
        Assert.Equal(["custom-2"], await db.Records.Select(r => r.Key).ToListAsync());
    }

    [Fact]
    public async Task Built_in_menus_cannot_be_deleted_and_missing_or_foreign_ones_are_NotFound()
    {
        using var t = new TestDb();
        var a = t.AddUser("9876543210", "a@x.com"); var b = t.AddUser("9123456780", "b@x.com");
        await t.Menus(a).CreateAsync(new("custom-1", "Pets", null), default);
        Assert.False((await t.Menus(a).DeleteAsync("home", default)).IsSuccess);
        Assert.Equal(ErrorType.NotFound, (await t.Menus(b).DeleteAsync("custom-1", default)).Error!.Type);
        Assert.Equal(ErrorType.NotFound, (await t.Menus(a).DeleteAsync("custom-77", default)).Error!.Type);
        await using var db = t.NewContext();
        Assert.Equal(1, await db.Menus.CountAsync());
    }
}

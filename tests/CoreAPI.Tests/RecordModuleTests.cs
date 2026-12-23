using CoreAPI.Application.Common;
using CoreAPI.Application.Features.Records;
using CoreAPI.Tests.Support;
using Microsoft.EntityFrameworkCore;
using static CoreAPI.Tests.Support.TestDb;

namespace CoreAPI.Tests;

/// <summary>Module: Records (every form entry) - insert, list, update, delete, user isolation, limits.</summary>
public class RecordModuleTests
{
    private const string Veg = """{ "provider":"Tomato", "number":"Mandi", "buyDate":"2026-12-22T09:00", "quantity":2, "unit":"kg", "amount":80, "mode":"UPI" }""";

    [Fact]
    public async Task Insert_sets_owner_key_json_and_timestamps()
    {
        using var t = new TestDb(); var uid = t.AddUser();
        var r = await t.Records(uid).CreateAsync(new("home:vegetable", J(Veg)), default);
        Assert.True(r.IsSuccess);
        await using var db = t.NewContext();
        var row = await db.Records.AsNoTracking().SingleAsync();
        Assert.Equal(uid, row.UserId);
        Assert.Equal("home:vegetable", row.Key);
        Assert.Equal(t.Clock.GetUtcNow().UtcDateTime, row.CreatedAt);
        Assert.Equal(row.CreatedAt, row.UpdatedAt);
        Assert.Contains("\"provider\":\"Tomato\"", row.DataJson);
    }

    [Fact]
    public async Task Insert_drops_unknown_fields_and_empty_optionals()
    {
        using var t = new TestDb(); var uid = t.AddUser();
        await t.Records(uid).CreateAsync(new("home:vegetable", J("""{ "provider":"Tomato", "number":"Mandi", "buyDate":"2026-12-22", "quantity":1, "unit":"kg", "amount":5, "mode":"", "evil":"<script>" }""")), default);
        await using var db = t.NewContext();
        var json = (await db.Records.AsNoTracking().SingleAsync()).DataJson;
        Assert.DoesNotContain("evil", json);
        Assert.DoesNotContain("mode", json);
    }

    [Theory]
    [InlineData("")]
    [InlineData("has space")]
    [InlineData("a;b")]
    [InlineData("nope")]
    [InlineData("home:nope")]
    public async Task Insert_with_bad_or_unknown_key_is_rejected(string key)
    {
        using var t = new TestDb(); var uid = t.AddUser();
        var r = await t.Records(uid).CreateAsync(new(key, J(Veg)), default);
        Assert.False(r.IsSuccess);
        await using var db = t.NewContext();
        Assert.Equal(0, await db.Records.CountAsync());
    }

    [Fact]
    public async Task List_returns_newest_first_and_only_that_key()
    {
        using var t = new TestDb(); var uid = t.AddUser();
        var svc = () => t.Records(uid);
        var a = (await svc().CreateAsync(new("home:vegetable", J(Veg)), default)).Value!;
        t.Clock.Advance(TimeSpan.FromMinutes(1));
        var b = (await svc().CreateAsync(new("home:vegetable", J(Veg)), default)).Value!;
        await svc().CreateAsync(new("home:fruit", J(Veg)), default);

        var list = (await svc().ListAsync("home:vegetable", default)).Value!;
        Assert.Equal([b.Id, a.Id], list.Select(x => x.Id));
    }

    [Fact]
    public async Task One_user_can_never_read_update_or_delete_another_users_record()
    {
        using var t = new TestDb();
        var alice = t.AddUser("9876543210", "a@x.com"); var bob = t.AddUser("9123456780", "b@x.com");
        var id = (await t.Records(alice).CreateAsync(new("home:vegetable", J(Veg)), default)).Value!.Id;

        Assert.Empty((await t.Records(bob).ListAsync("home:vegetable", default)).Value!);
        Assert.Equal(ErrorType.NotFound, (await t.Records(bob).UpdateAsync(id, new(J(Veg)), default)).Error!.Type);
        Assert.Equal(ErrorType.NotFound, (await t.Records(bob).DeleteAsync(id, default)).Error!.Type);
        await t.Records(bob).DeleteByKeyAsync("home:vegetable", default);

        await using var db = t.NewContext();
        Assert.Equal(1, await db.Records.CountAsync());     // still there
    }

    [Fact]
    public async Task Update_changes_json_and_bumps_UpdatedAt_but_keeps_owner_key_and_created()
    {
        using var t = new TestDb(); var uid = t.AddUser();
        var id = (await t.Records(uid).CreateAsync(new("home:vegetable", J(Veg)), default)).Value!.Id;
        t.Clock.Advance(TimeSpan.FromHours(1));
        var r = await t.Records(uid).UpdateAsync(id, new(J(Veg.Replace("80", "95"))), default);
        Assert.True(r.IsSuccess);
        await using var db = t.NewContext();
        var row = await db.Records.AsNoTracking().SingleAsync();
        Assert.Contains("\"amount\":95", row.DataJson);
        Assert.Equal("home:vegetable", row.Key);
        Assert.True(row.UpdatedAt > row.CreatedAt);
    }

    [Fact]
    public async Task Invalid_update_leaves_the_stored_row_unchanged()
    {
        using var t = new TestDb(); var uid = t.AddUser();
        var id = (await t.Records(uid).CreateAsync(new("home:vegetable", J(Veg)), default)).Value!.Id;
        var r = await t.Records(uid).UpdateAsync(id, new(J("""{ "provider":"X" }""")), default);
        Assert.False(r.IsSuccess);
        await using var db = t.NewContext();
        Assert.Contains("\"amount\":80", (await db.Records.AsNoTracking().SingleAsync()).DataJson);
    }

    [Fact]
    public async Task Update_or_delete_of_a_missing_id_is_NotFound()
    {
        using var t = new TestDb(); var uid = t.AddUser();
        Assert.Equal(ErrorType.NotFound, (await t.Records(uid).UpdateAsync(999, new(J(Veg)), default)).Error!.Type);
        Assert.Equal(ErrorType.NotFound, (await t.Records(uid).DeleteAsync(999, default)).Error!.Type);
    }

    [Fact]
    public async Task Delete_removes_only_that_row()
    {
        using var t = new TestDb(); var uid = t.AddUser();
        var a = (await t.Records(uid).CreateAsync(new("home:vegetable", J(Veg)), default)).Value!.Id;
        var b = (await t.Records(uid).CreateAsync(new("home:vegetable", J(Veg)), default)).Value!.Id;
        Assert.True((await t.Records(uid).DeleteAsync(a, default)).IsSuccess);
        await using var db = t.NewContext();
        Assert.Equal([b], await db.Records.Select(r => r.Id).ToListAsync());
    }

    [Fact]
    public async Task DeleteByKey_removes_all_entries_of_that_form_only()
    {
        using var t = new TestDb(); var uid = t.AddUser();
        for (var i = 0; i < 3; i++) await t.Records(uid).CreateAsync(new("home:vegetable", J(Veg)), default);
        await t.Records(uid).CreateAsync(new("home:fruit", J(Veg)), default);
        Assert.True((await t.Records(uid).DeleteByKeyAsync("home:vegetable", default)).IsSuccess);
        await using var db = t.NewContext();
        Assert.Equal(["home:fruit"], await db.Records.Select(r => r.Key).ToListAsync());
    }

    [Fact]
    public async Task Per_item_forms_need_a_valid_item_slug_in_the_key()
    {
        using var t = new TestDb(); var uid = t.AddUser();
        var ok = """{ "km":12000, "amount":500, "liters":4.5 }""";
        Assert.True((await t.Records(uid).CreateAsync(new("vehicle:two-wheeler:petrol", J(ok)), default)).IsSuccess);
        Assert.False((await t.Records(uid).CreateAsync(new("vehicle:petrol", J(ok)), default)).IsSuccess);
        Assert.False((await t.Records(uid).CreateAsync(new("vehicle:bad slug:petrol", J(ok)), default)).IsSuccess);
        Assert.False((await t.Records(uid).CreateAsync(new("home:x:vegetable", J(Veg)), default)).IsSuccess);
    }

    [Fact]
    public async Task Entry_limit_per_form_is_enforced()
    {
        using var t = new TestDb(); var uid = t.AddUser();
        await using (var db = t.NewContext())
        {
            db.Records.AddRange(Enumerable.Range(0, 5000).Select(_ => new CoreAPI.Domain.Entities.RecordEntry { UserId = uid, Key = "home:vegetable", DataJson = "{}" }));
            await db.SaveChangesAsync();
        }
        var r = await t.Records(uid).CreateAsync(new("home:vegetable", J(Veg)), default);
        Assert.Equal(ErrorType.Conflict, r.Error!.Type);
    }

    [Fact]
    public async Task Deleting_a_user_deletes_their_records()
    {
        using var t = new TestDb(); var uid = t.AddUser();
        await t.Records(uid).CreateAsync(new("home:vegetable", J(Veg)), default);
        await using var db = t.NewContext();
        await db.Users.Where(u => u.Id == uid).ExecuteDeleteAsync();
        Assert.Equal(0, await db.Records.CountAsync());
    }
}

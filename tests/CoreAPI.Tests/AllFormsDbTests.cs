using System.Text.Json;
using CoreAPI.Application.Common;
using CoreAPI.Application.Features.Records;
using CoreAPI.Application.Forms;
using CoreAPI.Tests.Support;
using Microsoft.EntityFrameworkCore;

namespace CoreAPI.Tests;

/// <summary>
/// Every form of the app (88 submenus, from catalog.json) is exercised against the database: insert, read back,
/// update, delete, and the validation of each required field. A failure names the menu and section.
/// </summary>
public class AllFormsDbTests
{
    private static readonly Catalog Cat = Catalog.Load();

    public static IEnumerable<object[]> Forms() => Cat.Forms.Select(f => new object[] { f.Menu, f.Section });

    private static FormSchema Form(string menu, string section) => Cat.Forms.Single(f => f.Menu == menu && f.Section == section);
    private static string KeyOf(FormSchema f) => f.PerItem ? $"{f.Menu}:i-test1:{f.Section}" : $"{f.Menu}:{f.Section}";

    /// <summary>A valid entry built from the form's own field list.</summary>
    public static Dictionary<string, object?> Sample(FormSchema f, bool includeOptional = true)
    {
        var d = new Dictionary<string, object?>();
        foreach (var fld in f.Fields.Where(x => x.Required || includeOptional))
            d[fld.Key] = fld.Digits is { } digits ? new string('7', digits) : fld.Type switch
            {
                "number" => 123.5m,
                "select" when fld.Key == "mode" => fld.Options!.First(o => o != "Cash"),   // Cash accepts no picture, and the sample has some
                "select" => fld.Options![0],
                "month" => "2026-12",
                "date" => "2026-12-22",
                "datetime-local" => "2026-12-22T10:30",
                "tel" => "9876543210",
                _ => "Sample",
            };
        foreach (var u in f.Uploads) d[u.Key] = u.Multiple ? new[] { TestDb.Png, TestDb.Jpeg } : TestDb.Png;
        return d;
    }

    private static JsonElement Json(object o) => JsonSerializer.SerializeToElement(o);

    [Fact]
    public void Catalog_contains_all_88_forms_and_every_menu_has_forms()
    {
        Assert.Equal(88, Cat.Forms.Count);
        foreach (var m in Cat.Menus.Where(m => m.Id != "shopping" && m.Id != "wallet"))
            Assert.Contains(Cat.Forms, f => f.Menu == m.Id);
    }

    [Theory, MemberData(nameof(Forms))]
    public async Task Insert_valid_entry_is_stored_and_read_back(string menu, string section)
    {
        using var t = new TestDb();
        var uid = t.AddUser();
        var f = Form(menu, section);
        var key = KeyOf(f);

        var created = await t.Records(uid).CreateAsync(new CreateRecordRequest(key, Json(Sample(f))), default);
        Assert.True(created.IsSuccess, $"[{menu} / {section}] insert failed: {Describe(created.Error)}");

        await using var db = t.NewContext();
        var row = await db.Records.AsNoTracking().SingleAsync();
        Assert.Equal(key, row.Key);
        Assert.Equal(uid, row.UserId);
        var stored = JsonDocument.Parse(row.DataJson).RootElement;
        foreach (var fld in f.Fields)
            Assert.True(stored.TryGetProperty(fld.Key, out _), $"[{menu} / {section}] field '{fld.Key}' was not saved");

        var listed = await t.Records(uid).ListAsync(key, default);
        Assert.Single(listed.Value!);
    }

    [Theory, MemberData(nameof(Forms))]
    public async Task Update_changes_the_stored_row(string menu, string section)
    {
        using var t = new TestDb();
        var uid = t.AddUser();
        var f = Form(menu, section);
        var key = KeyOf(f);
        var id = (await t.Records(uid).CreateAsync(new CreateRecordRequest(key, Json(Sample(f))), default)).Value!.Id;

        var edited = Sample(f);
        var text = f.Fields.FirstOrDefault(x => x.Type == "text");
        var num = f.Fields.FirstOrDefault(x => x.Type == "number");
        if (text is not null) edited[text.Key] = "Changed";
        if (num is not null) edited[num.Key] = 777m;
        if (f.Fields.Any(x => x.Key == "claim")) edited["claim"] = 1m; // keep claim <= amount
        var updated = await t.Records(uid).UpdateAsync(id, new UpdateRecordRequest(Json(edited)), default);
        Assert.True(updated.IsSuccess, $"[{menu} / {section}] update failed: {Describe(updated.Error)}");

        await using var db = t.NewContext();
        var json = JsonDocument.Parse((await db.Records.AsNoTracking().SingleAsync()).DataJson).RootElement;
        if (text is not null) Assert.Equal("Changed", json.GetProperty(text.Key).GetString());
        if (num is not null) Assert.Equal(777m, json.GetProperty(num.Key).GetDecimal());
    }

    [Theory, MemberData(nameof(Forms))]
    public async Task Delete_removes_the_row(string menu, string section)
    {
        using var t = new TestDb();
        var uid = t.AddUser();
        var f = Form(menu, section);
        var id = (await t.Records(uid).CreateAsync(new CreateRecordRequest(KeyOf(f), Json(Sample(f))), default)).Value!.Id;

        Assert.True((await t.Records(uid).DeleteAsync(id, default)).IsSuccess);
        await using var db = t.NewContext();
        Assert.Equal(0, await db.Records.CountAsync());
    }

    [Theory, MemberData(nameof(Forms))]
    public async Task Missing_required_field_is_rejected_and_nothing_is_stored(string menu, string section)
    {
        using var t = new TestDb();
        var uid = t.AddUser();
        var f = Form(menu, section);
        var key = KeyOf(f);

        foreach (var req in f.Fields.Where(x => x.Required))
        {
            var data = Sample(f);
            data.Remove(req.Key);
            var r = await t.Records(uid).CreateAsync(new CreateRecordRequest(key, Json(data)), default);
            Assert.False(r.IsSuccess, $"[{menu} / {section}] saved without required field '{req.Label}' ({req.Key})");
            Assert.Contains(req.Key, r.Error!.Fields!.Keys);
        }
        await using var db = t.NewContext();
        Assert.Equal(0, await db.Records.CountAsync());
    }

    [Theory, MemberData(nameof(Forms))]
    public async Task Wrong_type_or_unlisted_option_is_rejected(string menu, string section)
    {
        using var t = new TestDb();
        var uid = t.AddUser();
        var f = Form(menu, section);
        var key = KeyOf(f);

        foreach (var fld in f.Fields.Where(x => x.Type is "number" or "select" or "datetime-local" or "month"))
        {
            var data = Sample(f);
            data[fld.Key] = fld.Type switch { "number" => "abc", "select" => "NOT-AN-OPTION", _ => "31/12/2026" };
            var r = await t.Records(uid).CreateAsync(new CreateRecordRequest(key, Json(data)), default);
            Assert.False(r.IsSuccess, $"[{menu} / {section}] accepted a bad {fld.Type} value for '{fld.Label}' ({fld.Key})");
        }
        await using var db = t.NewContext();
        Assert.Equal(0, await db.Records.CountAsync());
    }

    [Theory, MemberData(nameof(Forms))]
    public async Task Required_only_entry_is_accepted(string menu, string section)
    {
        using var t = new TestDb();
        var uid = t.AddUser();
        var f = Form(menu, section);
        var r = await t.Records(uid).CreateAsync(new CreateRecordRequest(KeyOf(f), Json(Sample(f, includeOptional: false))), default);
        Assert.True(r.IsSuccess, $"[{menu} / {section}] optional fields should not be needed: {Describe(r.Error)}");
    }

    [Fact]
    public async Task Entry_with_a_fake_image_is_rejected_for_every_upload_field()
    {
        using var t = new TestDb();
        var uid = t.AddUser();
        var bad = new List<string>();
        foreach (var f in Cat.Forms.Where(f => f.Uploads.Count > 0))
            foreach (var u in f.Uploads)
            {
                var data = Sample(f);
                data[u.Key] = u.Multiple ? new[] { "data:text/html;base64,PHNjcmlwdD4=" } : "data:image/png;base64,AAAAAAAAAAAAAAAA";
                if ((await t.Records(uid).CreateAsync(new CreateRecordRequest(KeyOf(f), Json(data)), default)).IsSuccess)
                    bad.Add($"{f.Menu}/{f.Section}:{u.Key}");
            }
        Assert.True(bad.Count == 0, "Fake image accepted in: " + string.Join(", ", bad));
    }

    private static string Describe(Error? e) =>
        e is null ? "" : e.Message + (e.Fields is null ? "" : " " + string.Join("; ", e.Fields.Select(x => $"{x.Key}: {string.Join(",", x.Value)}")));
}

using CoreAPI.Application.Common;
using CoreAPI.Application.Features.Uploads;
using CoreAPI.Tests.Support;
using Microsoft.EntityFrameworkCore;

namespace CoreAPI.Tests;

/// <summary>Module: Uploads - image rows in the database and files in storage stay in step.</summary>
public class UploadModuleTests
{
    private static MemoryStream Png() => new(TestDb.PngBytes);

    [Fact]
    public async Task Upload_png_inserts_a_row_and_stores_the_file_under_the_users_folder()
    {
        using var t = new TestDb(); var uid = t.AddUser();
        var r = await t.Uploads(uid).UploadAsync(Png(), "../../bill.png", TestDb.PngBytes.Length, default);
        Assert.True(r.IsSuccess);
        await using var db = t.NewContext();
        var row = await db.Uploads.AsNoTracking().SingleAsync();
        Assert.Equal((uid, "image/png", "bill.png", (long)TestDb.PngBytes.Length), (row.UserId, row.ContentType, row.FileName, row.Size));
        Assert.StartsWith($"{uid}/", row.StorageKey);
        Assert.EndsWith(".png", row.StorageKey);
        Assert.Single(t.Storage.Files);
        Assert.True(t.Storage.Files.ContainsKey(row.StorageKey));
    }

    [Fact]
    public async Task Type_is_decided_by_the_bytes_not_the_name()
    {
        using var t = new TestDb(); var uid = t.AddUser();
        var fake = new MemoryStream("<script>alert(1)</script>"u8.ToArray());
        Assert.Equal(ErrorType.Validation, (await t.Uploads(uid).UploadAsync(fake, "x.png", fake.Length, default)).Error!.Type);
        var jpeg = new MemoryStream([0xFF, 0xD8, 0xFF, 0xE0, 1, 2, 3]);
        Assert.True((await t.Uploads(uid).UploadAsync(jpeg, "photo.txt", jpeg.Length, default)).IsSuccess);
        await using var db = t.NewContext();
        var row = await db.Uploads.AsNoTracking().SingleAsync();
        Assert.Equal(("image/jpeg", ".jpg"), (row.ContentType, Path.GetExtension(row.StorageKey)));
        Assert.Single(t.Storage.Files);
    }

    [Fact]
    public async Task Empty_oversize_and_unconfigured_storage_are_refused_without_a_row_or_file()
    {
        using var t = new TestDb(); var uid = t.AddUser();
        Assert.False((await t.Uploads(uid).UploadAsync(new MemoryStream(), "a.png", 0, default)).IsSuccess);
        Assert.Equal(ErrorType.TooLarge, (await t.Uploads(uid).UploadAsync(Png(), "a.png", UploadService.MaxBytes + 1, default)).Error!.Type);
        t.Storage.IsConfigured = false;
        Assert.Equal(ErrorType.Unavailable, (await t.Uploads(uid).UploadAsync(Png(), "a.png", TestDb.PngBytes.Length, default)).Error!.Type);
        await using var db = t.NewContext();
        Assert.Equal(0, await db.Uploads.CountAsync());
        Assert.Empty(t.Storage.Files);
    }

    [Fact]
    public async Task Delete_removes_the_row_and_the_file_and_other_users_cannot_delete_or_read_it()
    {
        using var t = new TestDb();
        var a = t.AddUser("9876543210", "a@x.com"); var b = t.AddUser("9123456780", "b@x.com");
        var id = (await t.Uploads(a).UploadAsync(Png(), "a.png", TestDb.PngBytes.Length, default)).Value!.Id;
        Assert.Equal(ErrorType.NotFound, (await t.Uploads(b).DeleteAsync(id, default)).Error!.Type);
        Assert.Equal(ErrorType.NotFound, (await t.Uploads(b).GetAsync(id, default)).Error!.Type);
        Assert.True((await t.Uploads(a).GetAsync(id, default)).IsSuccess);
        Assert.True((await t.Uploads(a).DeleteAsync(id, default)).IsSuccess);
        await using var db = t.NewContext();
        Assert.Equal(0, await db.Uploads.CountAsync());
        Assert.Empty(t.Storage.Files);
        Assert.Equal(ErrorType.NotFound, (await t.Uploads(a).DeleteAsync(id, default)).Error!.Type);
    }
}

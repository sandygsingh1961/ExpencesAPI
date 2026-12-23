using CoreAPI.Application.Common;
using CoreAPI.Tests.Support;
using Microsoft.EntityFrameworkCore;

namespace CoreAPI.Tests;

/// <summary>Download links for uploaded images (the link the app opens or shares): who may get one, and when it stops working.</summary>
public class UploadDownloadTests
{
    private static MemoryStream Png() => new(TestDb.PngBytes);

    [Fact]
    public async Task The_owner_gets_a_download_link_for_the_stored_file()
    {
        using var t = new TestDb(); var uid = t.AddUser();
        var up = (await t.Uploads(uid).UploadAsync(Png(), "bill.png", TestDb.PngBytes.Length, default)).Value!;

        var got = await t.Uploads(uid).GetAsync(up.Id, default);

        Assert.True(got.IsSuccess);
        await using var db = t.NewContext();
        var row = await db.Uploads.AsNoTracking().SingleAsync();
        Assert.Equal($"https://files.test/{row.StorageKey}", got.Value!.Url);   // the link points at the stored key
        Assert.Equal(("bill.png", "image/png"), (got.Value.FileName, got.Value.ContentType));
        Assert.DoesNotContain(row.StorageKey, got.Value.FileName);
    }

    [Fact]
    public async Task Another_user_cannot_get_a_download_link()
    {
        using var t = new TestDb(); var owner = t.AddUser(); var other = t.AddUser("9000000001", "o@b.com");
        var up = (await t.Uploads(owner).UploadAsync(Png(), "bill.png", TestDb.PngBytes.Length, default)).Value!;

        Assert.Equal(ErrorType.NotFound, (await t.Uploads(other).GetAsync(up.Id, default)).Error!.Type);
        Assert.Equal(ErrorType.NotFound, (await t.Uploads(other).DeleteAsync(up.Id, default)).Error!.Type);
        Assert.Single(t.Storage.Files);                                          // the owner's file is untouched
    }

    [Fact]
    public async Task After_delete_the_link_is_gone_and_so_is_the_file()
    {
        using var t = new TestDb(); var uid = t.AddUser();
        var up = (await t.Uploads(uid).UploadAsync(Png(), "bill.png", TestDb.PngBytes.Length, default)).Value!;

        Assert.True((await t.Uploads(uid).DeleteAsync(up.Id, default)).IsSuccess);

        Assert.Equal(ErrorType.NotFound, (await t.Uploads(uid).GetAsync(up.Id, default)).Error!.Type);
        Assert.Empty(t.Storage.Files);
        await using var db = t.NewContext();
        Assert.Equal(0, await db.Uploads.CountAsync());
    }

    [Fact]
    public async Task Without_storage_nothing_is_uploaded_and_no_row_is_left()
    {
        using var t = new TestDb(); var uid = t.AddUser();
        t.Storage.IsConfigured = false;

        var r = await t.Uploads(uid).UploadAsync(Png(), "bill.png", TestDb.PngBytes.Length, default);

        Assert.Equal(ErrorType.Unavailable, r.Error!.Type);
        await using var db = t.NewContext();
        Assert.Equal(0, await db.Uploads.CountAsync());
        Assert.Empty(t.Storage.Files);
    }
}

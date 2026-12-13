using CoreAPI.Application.Abstractions;
using CoreAPI.Application.Common;
using CoreAPI.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace CoreAPI.Application.Features.Uploads;

public sealed record UploadDto(int Id, string FileName, string ContentType, long Size, DateTime CreatedAt, string Url, DateTimeOffset UrlExpiresAt);

public interface IUploadService
{
    Task<Result<UploadDto>> UploadAsync(Stream content, string fileName, long length, CancellationToken ct);
    Task<Result<UploadDto>> GetAsync(int id, CancellationToken ct);
    Task<Result> DeleteAsync(int id, CancellationToken ct);
}

public sealed class UploadService(IAppDbContext db, ICurrentUser user, IFileStorage storage, TimeProvider clock, ILogger<UploadService> log) : IUploadService
{
    public const long MaxBytes = 5_000_000;

    private IQueryable<Upload> Mine => db.Uploads.Where(u => u.UserId == user.Id);

    public async Task<Result<UploadDto>> UploadAsync(Stream content, string fileName, long length, CancellationToken ct)
    {
        if (!storage.IsConfigured) return Error.Unavailable("Image storage is not configured.");
        if (length <= 0) return Error.Validation("The file is empty.");
        if (length > MaxBytes) return Error.TooLarge("The image must be 5 MB or smaller.");

        // Read into memory (<= 5 MB) so the type is decided by the bytes, not by the name or the Content-Type the client sent.
        using var buffer = new MemoryStream((int)length);
        await content.CopyToAsync(buffer, ct);
        if (buffer.Length > MaxBytes) return Error.TooLarge("The image must be 5 MB or smaller.");
        var (contentType, ext) = Sniff(buffer.GetBuffer().AsSpan(0, (int)buffer.Length));
        if (contentType is null) return Error.Validation("Only a JPEG or PNG image is allowed.");

        var key = $"{user.Id}/{Guid.NewGuid():N}{ext}";
        buffer.Position = 0;
        await storage.PutAsync(key, buffer, contentType, ct);

        var row = new Upload { UserId = user.Id, StorageKey = key, FileName = SafeName(fileName), ContentType = contentType, Size = buffer.Length };
        try
        {
            db.Uploads.Add(row);
            await db.SaveChangesAsync(ct);
        }
        catch
        {
            await storage.DeleteAsync(key, CancellationToken.None);   // no orphan file if the row could not be saved
            throw;
        }
        log.LogInformation("User {UserId} uploaded image {UploadId} ({Size} bytes) to {Key}", user.Id, row.Id, row.Size, key);
        return ToDto(row);
    }

    public async Task<Result<UploadDto>> GetAsync(int id, CancellationToken ct)
    {
        var row = await Mine.AsNoTracking().FirstOrDefaultAsync(u => u.Id == id, ct);
        return row is null ? Error.NotFound() : ToDto(row);
    }

    public async Task<Result> DeleteAsync(int id, CancellationToken ct)
    {
        var row = await Mine.FirstOrDefaultAsync(u => u.Id == id, ct);
        if (row is null) return Error.NotFound();
        await storage.DeleteAsync(row.StorageKey, ct);
        db.Uploads.Remove(row);
        await db.SaveChangesAsync(ct);
        log.LogInformation("User {UserId} deleted image {UploadId}", user.Id, id);
        return Result.Success();
    }

    private UploadDto ToDto(Upload u)
    {
        var (url, expires) = storage.CreateDownloadUrl(u.StorageKey);
        return new(u.Id, u.FileName, u.ContentType, u.Size, u.CreatedAt, url, expires);
    }

    private static (string? ContentType, string Ext) Sniff(ReadOnlySpan<byte> b)
    {
        if (b.Length >= 3 && b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF) return ("image/jpeg", ".jpg");
        if (b.Length >= 8 && b[..8].SequenceEqual(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A })) return ("image/png", ".png");
        return (null, "");
    }

    private static string SafeName(string name)
    {
        name = Path.GetFileName(name ?? "");
        name = new string(name.Where(c => !char.IsControl(c)).ToArray()).Trim();
        return name.Length == 0 ? "image" : name.Length > 200 ? name[^200..] : name;
    }
}

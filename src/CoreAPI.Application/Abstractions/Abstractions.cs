using CoreAPI.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace CoreAPI.Application.Abstractions;

/// <summary>The data the application needs; implemented by the EF Core context in Infrastructure.</summary>
public interface IAppDbContext
{
    DbSet<User> Users { get; }
    DbSet<OtpCode> OtpCodes { get; }
    DbSet<RecordEntry> Records { get; }
    DbSet<Item> Items { get; }
    DbSet<MenuEntry> Menus { get; }
    DbSet<Upload> Uploads { get; }
    DatabaseFacade Database { get; }
    Task<int> SaveChangesAsync(CancellationToken ct = default);
}

/// <summary>The logged-in user of the current request.</summary>
public interface ICurrentUser { int Id { get; } }

/// <summary>Delivers a one-time code to the user (email today; SMS is possible by implementing this).</summary>
public interface IOtpSender { Task SendOtpAsync(string email, string otp, CancellationToken ct = default); }

public sealed record AccessToken(string Value, DateTimeOffset ExpiresAt);
public interface ITokenService { AccessToken Create(User user); }

/// <summary>Keyed hash (HMAC) so a leaked database cannot be used to brute-force the 6-digit OTPs.</summary>
public interface ISecretHasher
{
    byte[] Hash(string value);
    bool Verify(string value, byte[] hash);
}

/// <summary>Object storage for uploaded files (S3 today).</summary>
public interface IFileStorage
{
    bool IsConfigured { get; }
    Task PutAsync(string key, Stream content, string contentType, CancellationToken ct = default);
    Task DeleteAsync(string key, CancellationToken ct = default);
    /// <summary>A temporary link the browser can open directly; the bucket itself stays private.</summary>
    (string Url, DateTimeOffset ExpiresAt) CreateDownloadUrl(string key);
}

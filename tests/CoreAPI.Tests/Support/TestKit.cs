using System.Text.Json;
using CoreAPI.Application.Abstractions;
using CoreAPI.Application.Features.Auth;
using CoreAPI.Application.Features.Items;
using CoreAPI.Application.Features.Menus;
using CoreAPI.Application.Features.Records;
using CoreAPI.Application.Features.Uploads;
using CoreAPI.Application.Forms;
using CoreAPI.Application.Options;
using CoreAPI.Domain.Entities;
using CoreAPI.Infrastructure.Persistence;
using CoreAPI.Infrastructure.Security;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace CoreAPI.Tests.Support;

public sealed class FixedUser(int id) : ICurrentUser { public int Id { get; } = id; }

public sealed class FakeClock(DateTimeOffset start) : TimeProvider
{
    private DateTimeOffset _now = start;
    public override DateTimeOffset GetUtcNow() => _now;
    public void Advance(TimeSpan by) => _now += by;
}

public sealed class CapturingSender : IOtpSender
{
    public List<(string Email, string Otp)> Sent { get; } = [];
    public bool Fail { get; set; }
    public string LastOtp => Sent[^1].Otp;
    public Task SendOtpAsync(string email, string otp, CancellationToken ct = default)
    {
        if (Fail) throw new InvalidOperationException("SMTP down");
        Sent.Add((email, otp));
        return Task.CompletedTask;
    }
}

public sealed class FakeStorage : IFileStorage
{
    public bool IsConfigured { get; set; } = true;
    public Dictionary<string, byte[]> Files { get; } = [];
    public Task PutAsync(string key, Stream content, string contentType, CancellationToken ct = default)
    {
        using var m = new MemoryStream(); content.CopyTo(m); Files[key] = m.ToArray(); return Task.CompletedTask;
    }
    public Task DeleteAsync(string key, CancellationToken ct = default) { Files.Remove(key); return Task.CompletedTask; }
    public (string Url, DateTimeOffset ExpiresAt) CreateDownloadUrl(string key) => ($"https://files.test/{key}", DateTimeOffset.UnixEpoch);
}

/// <summary>
/// A real relational database for each test. SQLite in memory by default; set EXPENCES_TEST_SQLSERVER to a SQL Server
/// connection string (e.g. "Server=localhost;User Id=sa;Password=...;TrustServerCertificate=True") to run every test on
/// SQL Server instead (each test gets its own temporary database).
/// </summary>
public sealed class TestDb : IDisposable
{
    public static readonly FormCatalog Catalog = new();
    public static readonly FormValidator Validator = new();
    private static readonly string? SqlServer = Environment.GetEnvironmentVariable("EXPENCES_TEST_SQLSERVER");

    private readonly SqliteConnection? _sqlite;
    private readonly string? _sqlServerDb;
    private readonly DbContextOptions<AppDbContext> _options;

    public FakeClock Clock { get; } = new(new DateTimeOffset(2026, 12, 22, 10, 0, 0, TimeSpan.Zero));
    public CapturingSender Sender { get; } = new();
    public FakeStorage Storage { get; } = new();

    public TestDb()
    {
        var builder = new DbContextOptionsBuilder<AppDbContext>();
        if (SqlServer is null)
        {
            _sqlite = new SqliteConnection("Data Source=:memory:");
            _sqlite.Open();
            builder.UseSqlite(_sqlite);
        }
        else
        {
            _sqlServerDb = "expences_test_" + Guid.NewGuid().ToString("N");
            builder.UseSqlServer(new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(SqlServer) { InitialCatalog = _sqlServerDb }.ConnectionString);
        }
        _options = builder.Options;
        using var db = NewContext();
        db.Database.EnsureCreated();
    }

    /// <summary>A new context, like one web request gets. Use another one to read back what was really written.</summary>
    public AppDbContext NewContext() => new(_options, Clock);

    public int AddUser(string mobile = "9876543210", string email = "a@b.com", string name = "Test")
    {
        using var db = NewContext();
        var u = new User { Name = name, Mobile = mobile, Email = email, JoinedAt = Clock.GetUtcNow().UtcDateTime };
        db.Users.Add(u);
        db.SaveChanges();
        return u.Id;
    }

    public RecordService Records(int userId) => new(NewContext(), new FixedUser(userId), Catalog, Validator, NullLogger<RecordService>.Instance);
    public ItemService Items(int userId) => new(NewContext(), new FixedUser(userId), Catalog, NullLogger<ItemService>.Instance);
    public MenuService Menus(int userId) => new(NewContext(), new FixedUser(userId), Catalog, Clock, NullLogger<MenuService>.Instance);
    public UploadService Uploads(int userId) => new(NewContext(), new FixedUser(userId), Storage, Clock, NullLogger<UploadService>.Instance);

    public OtpOptions OtpSettings { get; } = new();
    public IOtpService Otp(IOtpSender? sender = null)
    {
        var hasher = new SecretHasher(Options.Create(new JwtOptions { Key = new string('k', 40), Issuer = "t", Audience = "t" }));
        return new OtpService(NewContext(), sender ?? Sender, hasher, Clock, Options.Create(OtpSettings), NullLogger<OtpService>.Instance);
    }
    public AuthService Auth(IOtpSender? sender = null)
    {
        var jwt = Options.Create(new JwtOptions { Key = new string('k', 40), Issuer = "t", Audience = "t" });
        return new AuthService(NewContext(), Otp(sender), new TokenService(jwt, Clock), Catalog, Clock, NullLogger<AuthService>.Instance);
    }

    public static JsonElement J(string json) => JsonDocument.Parse(json).RootElement.Clone();

    public void Dispose()
    {
        _sqlite?.Dispose();
        if (_sqlServerDb is not null)
        {
            using var db = NewContext();
            db.Database.EnsureDeleted();
        }
    }

    // A 1x1 PNG / a JPEG header as data URLs (valid for the upload checks).
    public const string Png = "data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg==";
    public const string Jpeg = "data:image/jpeg;base64,/9j/4AAQSkZJRgABAQEASABIAAD/2wBDAAMCAgMCAgMDAwMEAwMEBQgFBQQEBQoHBwYIDAoMDAsKCwsNDhIQDQ4RDgsLEBYQERMUFRUVDA8XGBYUGBIUFRT/";
    public static readonly byte[] PngBytes = Convert.FromBase64String(Png["data:image/png;base64,".Length..]);
}

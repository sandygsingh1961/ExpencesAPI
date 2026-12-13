using CoreAPI.Application.Abstractions;
using CoreAPI.Application.Common;
using CoreAPI.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace CoreAPI.Infrastructure.Persistence;

public class AppDbContext(DbContextOptions<AppDbContext> options, TimeProvider clock) : DbContext(options), IAppDbContext
{
    public DbSet<User> Users => Set<User>();
    public DbSet<OtpCode> OtpCodes => Set<OtpCode>();
    public DbSet<RecordEntry> Records => Set<RecordEntry>();
    public DbSet<Item> Items => Set<Item>();
    public DbSet<MenuEntry> Menus => Set<MenuEntry>();
    public DbSet<Upload> Uploads => Set<Upload>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<User>(e =>
        {
            e.Property(u => u.Name).HasMaxLength(100);
            e.Property(u => u.Mobile).HasMaxLength(15);
            e.Property(u => u.Email).HasMaxLength(254);
            e.HasIndex(u => u.Mobile).IsUnique();
            e.HasIndex(u => u.Email).IsUnique();
        });
        b.Entity<OtpCode>(e =>
        {
            e.Property(c => c.Mobile).HasMaxLength(15);
            e.Property(c => c.Email).HasMaxLength(254);
            e.Property(c => c.CodeHash).HasMaxLength(32);
            e.HasIndex(c => new { c.Mobile, c.Purpose, c.CreatedAt });
            e.HasIndex(c => new { c.Email, c.CreatedAt });
            e.HasIndex(c => c.ExpiresAt);
        });
        b.Entity<RecordEntry>(e =>
        {
            e.Property(r => r.Key).HasMaxLength(100);
            e.HasIndex(r => new { r.UserId, r.Key, r.CreatedAt });
        });
        b.Entity<Item>(e =>
        {
            e.Property(i => i.Menu).HasMaxLength(50);
            e.Property(i => i.Slug).HasMaxLength(50);
            e.Property(i => i.Name).HasMaxLength(60);
            e.Property(i => i.Icon).HasMaxLength(16);
            e.HasIndex(i => new { i.UserId, i.Menu, i.Slug }).IsUnique();
        });
        b.Entity<MenuEntry>(e =>
        {
            e.Property(m => m.MenuKey).HasMaxLength(100);
            e.Property(m => m.Name).HasMaxLength(30);
            e.Property(m => m.Icon).HasMaxLength(16);
            e.Ignore(m => m.IsCustom);
            e.HasIndex(m => new { m.UserId, m.MenuKey }).IsUnique();
        });
        b.Entity<Upload>(e =>
        {
            e.Property(u => u.StorageKey).HasMaxLength(300);
            e.Property(u => u.FileName).HasMaxLength(200);
            e.Property(u => u.ContentType).HasMaxLength(50);
            e.HasIndex(u => u.StorageKey).IsUnique();
            e.HasIndex(u => new { u.UserId, u.CreatedAt });
        });
        // Rows of UserOwnedEntity types reach User through the User navigation: required FK, deleted with the user.
    }

    // Dates are stored and returned as UTC, so the API always sends "...Z" timestamps.
    protected override void ConfigureConventions(ModelConfigurationBuilder c) =>
        c.Properties<DateTime>().HaveConversion<UtcDateTimeConverter>();

    public override Task<int> SaveChangesAsync(CancellationToken ct = default)
    {
        var now = clock.UtcNow();
        foreach (var e in ChangeTracker.Entries<UserOwnedEntity>())
        {
            if (e.State == EntityState.Added) e.Entity.CreatedAt = e.Entity.UpdatedAt = now;
            else if (e.State == EntityState.Modified) e.Entity.UpdatedAt = now;
        }
        return base.SaveChangesAsync(ct);
    }

    private sealed class UtcDateTimeConverter() : ValueConverter<DateTime, DateTime>(
        v => v.ToUniversalTime(), v => DateTime.SpecifyKind(v, DateTimeKind.Utc));
}

namespace CoreAPI.Domain.Entities;

public abstract class Entity
{
    public int Id { get; set; }
}

/// <summary>Anything a user owns and can edit. Every query on these is scoped by <see cref="UserId"/>.</summary>
public abstract class UserOwnedEntity : Entity
{
    public int UserId { get; set; }
    public User? User { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

public class User : Entity
{
    public string Name { get; set; } = "";
    public string Mobile { get; set; } = "";
    public string Email { get; set; } = "";   // lower-case; the OTP is sent here
    public DateTime JoinedAt { get; set; }
}

public enum OtpPurpose { Login = 0, Register = 1 }

public class OtpCode : Entity
{
    public string Mobile { get; set; } = "";
    public string Email { get; set; } = "";   // where this code was sent
    public byte[] CodeHash { get; set; } = [];
    public OtpPurpose Purpose { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime ExpiresAt { get; set; }
    public int Attempts { get; set; }
    public bool Used { get; set; }
}

/// <summary>One saved form entry. <see cref="Key"/> says which form ("vehicle:two-wheeler:petrol"); the values are JSON.</summary>
public class RecordEntry : UserOwnedEntity
{
    public string Key { get; set; } = "";
    public string DataJson { get; set; } = "{}";
}

/// <summary>A vehicle, flat, family member or child that a menu asks you to pick first.</summary>
public class Item : UserOwnedEntity
{
    public string Menu { get; set; } = "";
    public string Slug { get; set; } = "";   // the id the app uses: "two-wheeler", "f-1", "child-2" ...
    public string Name { get; set; } = "";
    public string? Icon { get; set; }
    public string? Image { get; set; }       // data URL; move to blob storage in production
    public string DetailsJson { get; set; } = "{}";
}

/// <summary>A menu the user added ("custom-123") or a rename/hide of a built-in menu or section.</summary>
public class MenuEntry : UserOwnedEntity
{
    public const string CustomPrefix = "custom-";
    public string MenuKey { get; set; } = "";
    public string Name { get; set; } = "";
    public string? Icon { get; set; }
    public bool Hidden { get; set; }
    public bool IsCustom => MenuKey.StartsWith(CustomPrefix, StringComparison.Ordinal);
}

/// <summary>An image the app uploaded. The bytes live in S3 under <see cref="StorageKey"/>; this row says who owns it.</summary>
public class Upload : UserOwnedEntity
{
    public string StorageKey { get; set; } = "";   // key inside the bucket prefix: "{userId}/{guid}.jpg"
    public string FileName { get; set; } = "";     // original name, for display only (never used in the key)
    public string ContentType { get; set; } = "";  // image/jpeg or image/png
    public long Size { get; set; }
}

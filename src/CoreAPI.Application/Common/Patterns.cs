using System.Text.RegularExpressions;

namespace CoreAPI.Application.Common;

/// <summary>Validation patterns shared by DTO attributes and services (one definition each).</summary>
public static partial class Patterns
{
    public const string Mobile = @"^[6-9]\d{9}$";          // 10 digits, as the app validates
    public const string Otp = @"^\d{6}$";
    public const string Key = @"^[\w:\-]{1,100}$";         // a form key / menu id: letters, digits, _ : -
    public const string Slug = @"^[\w\-]{1,50}$";          // an item id
    public const string Custom = @"^custom-\d{1,20}$";

    [GeneratedRegex(Key)] public static partial Regex KeyRegex();
    [GeneratedRegex(Slug)] public static partial Regex SlugRegex();
    [GeneratedRegex(Custom)] public static partial Regex CustomRegex();
}

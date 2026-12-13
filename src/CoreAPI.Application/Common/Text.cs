using System.Globalization;

namespace CoreAPI.Application.Common;

/// <summary>Small text rules reused by items and menus.</summary>
public static class Text
{
    /// <summary>Trims; returns null when empty.</summary>
    public static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    public static bool HasControl(string s) => s.Any(char.IsControl);

    /// <summary>A name shown in the UI: required, limited length, no control characters.</summary>
    public static string? NameProblem(string? name, int max) =>
        Clean(name) is not { } n ? "Name is required."
        : new StringInfo(n).LengthInTextElements > max ? $"Name must be at most {max} characters."
        : HasControl(n) ? "Name contains invalid characters." : null;

    /// <summary>An emoji icon: a few characters, nothing that could be markup.</summary>
    public static bool IsSafeIcon(string? icon) =>
        icon is null || (icon.Length <= 16 && !HasControl(icon) && icon.IndexOfAny(['<', '>', '&', '"', '\'']) < 0);
}

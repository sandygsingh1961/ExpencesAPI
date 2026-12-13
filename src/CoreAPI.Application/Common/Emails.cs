using System.Net.Mail;

namespace CoreAPI.Application.Common;

public static class Emails
{
    /// <summary>Trims and lower-cases a valid address; returns null when it is not a plain "name@domain.tld" address.</summary>
    public static string? Normalize(string? value)
    {
        var e = value?.Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(e) || e.Length > 254 || e.Any(c => char.IsWhiteSpace(c) || char.IsControl(c))) return null;
        if (!MailAddress.TryCreate(e, out var m) || m.Address != e) return null;   // rejects "Name <a@b.c>" and similar
        return m.Host.Contains('.') ? e : null;
    }
}

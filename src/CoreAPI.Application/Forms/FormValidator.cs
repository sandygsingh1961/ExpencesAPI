using System.Buffers;
using System.Globalization;
using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.RegularExpressions;
using CoreAPI.Application.Common;

namespace CoreAPI.Application.Forms;

public interface IFormValidator
{
    /// <summary>Checks <paramref name="data"/> against the form and returns it cleaned (known fields only, trimmed, empty values dropped).</summary>
    Result<RawJson> Validate(FormSchema form, JsonElement data);
}

public sealed class FormValidator : IFormValidator
{
    public const int MaxImagesPerField = 6;
    public const int MaxImageChars = 2_000_000;
    public const int MaxTotalChars = 5_000_000;
    private const int DefaultTextLength = 200;

    public Result<RawJson> Validate(FormSchema form, JsonElement data)
    {
        if (data.ValueKind != JsonValueKind.Object) return Error.Validation("Data must be a JSON object.");
        if (data.GetRawText().Length > MaxTotalChars) return Error.TooLarge("Entry is too large.");

        var errors = new Dictionary<string, List<string>>();
        void Fail(string key, string message) => (errors.TryGetValue(key, out var l) ? l : errors[key] = []).Add(message);

        using var buffer = new MemoryStream();
        using (var w = new Utf8JsonWriter(buffer))
        {
            w.WriteStartObject();
            var numbers = new Dictionary<string, decimal>();
            string? mode = null;

            foreach (var f in form.Fields)
            {
                if (!Present(data, f.Key, out var v)) { if (f.Required) Fail(f.Key, $"{f.Label} is required."); continue; }
                if (CheckField(f, v, out var write, out var number) is { } problem) { Fail(f.Key, problem); continue; }
                w.WritePropertyName(f.Key);
                write!(w);
                if (number is { } n) numbers[f.Key] = n;
                if (f.Key == "mode" && v.ValueKind == JsonValueKind.String) mode = v.GetString()?.Trim();
            }

            foreach (var u in form.Uploads)
            {
                if (!Present(data, u.Key, out var v)) continue;
                // Paid in cash: there is nothing to prove, so no picture is accepted (payment screenshot, damage photos ...).
                if (mode == "Cash") { Fail(u.Key, "No picture is accepted when the payment mode is Cash."); continue; }
                var images = u.Multiple ? ReadList(v) : v.ValueKind == JsonValueKind.String ? [v.GetString()!] : null;
                if (images is null) { Fail(u.Key, "Invalid upload."); continue; }
                if (images.Count > (u.Multiple ? MaxImagesPerField : 1)) { Fail(u.Key, $"At most {MaxImagesPerField} images."); continue; }
                if (images.FirstOrDefault(i => !ImageData.IsValid(i)) is not null) { Fail(u.Key, "Only valid JPEG or PNG images are allowed."); continue; }
                w.WritePropertyName(u.Key);
                if (u.Multiple) { w.WriteStartArray(); foreach (var i in images) w.WriteStringValue(i); w.WriteEndArray(); }
                else w.WriteStringValue(images[0]);
            }

            foreach (var r in form.Rules)
                if (numbers.TryGetValue(r.Field, out var a) && numbers.TryGetValue(r.NotAbove, out var b) && a > b) Fail(r.Field, r.Message);

            w.WriteEndObject();
        }

        return errors.Count > 0
            ? Error.Validation(errors.ToDictionary(e => e.Key, e => e.Value.ToArray()))
            : new RawJson(System.Text.Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length));
    }

    // The app sends "" or null for an empty optional field; both mean "not given".
    private static bool Present(JsonElement data, string key, out JsonElement value)
    {
        value = default;
        if (!data.TryGetProperty(key, out value)) return false;
        return value.ValueKind switch
        {
            JsonValueKind.Null or JsonValueKind.Undefined => false,
            JsonValueKind.String => !string.IsNullOrWhiteSpace(value.GetString()),
            JsonValueKind.Array => value.GetArrayLength() > 0,
            _ => true,
        };
    }

    private static List<string>? ReadList(JsonElement v)
    {
        if (v.ValueKind != JsonValueKind.Array) return null;
        var list = new List<string>(v.GetArrayLength());
        foreach (var e in v.EnumerateArray()) { if (e.ValueKind != JsonValueKind.String) return null; list.Add(e.GetString()!); }
        return list;
    }

    private static bool LeadingZero(string t) => t.Length > 1 && t[0] == '0' && char.IsAsciiDigit(t[1]);

    private static bool TryNumber(JsonElement v, out decimal n)
    {
        n = 0;
        return v.ValueKind switch
        {
            JsonValueKind.Number => v.TryGetDecimal(out n),
            // Digits and an optional decimal point only: no thousands separator ("1,000"), exponent, sign or leading zero ("007").
            JsonValueKind.String => v.GetString() is { } t && !LeadingZero(t)
                && decimal.TryParse(t, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out n),
            _ => false,
        };
    }

    private static readonly ConcurrentDictionary<string, Regex> AllowedPatterns = new();

    /// <summary>The catalog's <c>allowed</c> value is the inside of a regex character class, as the app uses it. It is generated, not user input.</summary>
    private static Regex AllowedChars(string allowed) => AllowedPatterns.GetOrAdd(allowed, a =>
        new Regex($"^[{a}]*$", RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100)));

    // What a browser date-and-time picker sends (seconds are optional); a plain date from older entries is accepted too.
    private static readonly string[] DateTimeFormats =
        ["yyyy-MM-ddTHH:mm", "yyyy-MM-ddTHH:mm:ss", "yyyy-MM-ddTHH:mm:ss.fff", "yyyy-MM-dd"];

    /// <summary>Returns an error message, or null and the writer for the cleaned value.</summary>
    private static string? CheckField(FieldSchema f, JsonElement v, out Action<Utf8JsonWriter>? write, out decimal? number)
    {
        write = null; number = null;
        if (f.Type == "number")
        {
            if (!TryNumber(v, out var n)) return $"{f.Label} must be a number.";
            if (n < 0 || n > 1_000_000_000_000m) return $"{f.Label} must be zero or more.";
            if ((f.Positive == true || f.Required) && n <= 0) return $"{f.Label} must be greater than 0.";   // an optional number may be 0
            number = n; write = w => w.WriteNumberValue(n);
            return null;
        }

        if (v.ValueKind != JsonValueKind.String) return $"{f.Label} must be text.";
        var s = v.GetString()!.Trim();
        var max = f.MaxLength ?? (f.Type == "tel" ? 30 : DefaultTextLength);
        if (s.Length > max) return $"{f.Label} must be at most {max} characters.";
        if (s.Any(char.IsControl)) return $"{f.Label} contains invalid characters.";
        if (f.Digits is { } d && (s.Length != d || !s.All(char.IsAsciiDigit))) return $"{f.Label} must be exactly {d} digits.";
        if (f.MinLength is { } min && s.Length < min) return $"{f.Label} must be at least {min} characters.";
        if (f.Allowed is { Length: > 0 } allowed && !AllowedChars(allowed).IsMatch(s)) return $"{f.Label} contains characters that are not allowed.";

        var bad = f.Type switch
        {
            "date" => !DateTime.TryParseExact(s, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _),
            "month" => !DateTime.TryParseExact(s, "yyyy-MM", CultureInfo.InvariantCulture, DateTimeStyles.None, out _),
            "datetime-local" => !DateTime.TryParseExact(s, DateTimeFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out _),
            "select" => f.Options is null || !f.Options.Contains(s, StringComparer.Ordinal),
            _ => false,
        };
        if (bad) return f.Type switch
        {
            "date" => $"{f.Label} must be a date (yyyy-MM-dd).",
            "month" => $"{f.Label} must be a month (yyyy-MM).",
            "datetime-local" => $"{f.Label} must be a date and time (yyyy-MM-ddTHH:mm).",
            _ => $"{f.Label} must be one of: {string.Join(", ", f.Options ?? [])}.",
        };
        write = w => w.WriteStringValue(s);
        return null;
    }
}

/// <summary>Checks a base64 data URL really is a JPEG or PNG (header bytes), not just labelled as one.</summary>
public static class ImageData
{
    private const string Jpeg = "data:image/jpeg;base64,", Png = "data:image/png;base64,";

    public static bool IsValid(string? value)
    {
        if (value is null || value.Length > FormValidator.MaxImageChars) return false;
        var isJpeg = value.StartsWith(Jpeg, StringComparison.Ordinal);
        if (!isJpeg && !value.StartsWith(Png, StringComparison.Ordinal)) return false;

        var b64 = value.AsSpan(isJpeg ? Jpeg.Length : Png.Length);
        var rented = ArrayPool<byte>.Shared.Rent(b64.Length / 4 * 3 + 3);
        try
        {
            if (!Convert.TryFromBase64Chars(b64, rented, out var n) || n < 8) return false;
            return isJpeg ? rented[0] == 0xFF && rented[1] == 0xD8 && rented[2] == 0xFF
                          : rented[0] == 0x89 && rented[1] == 0x50 && rented[2] == 0x4E && rented[3] == 0x47;
        }
        finally { ArrayPool<byte>.Shared.Return(rented); }
    }
}

using System.Text.Json;
using System.Text.Json.Serialization;

namespace CoreAPI.Application.Forms;

/// <summary>
/// One field of a form. MinLength / Allowed (a regex character-class body such as <c>\p{L}\p{N} ,/</c>) / Digits (exactly n digits)
/// / Positive (a number above zero) are optional rules declared in the app's form definitions.
/// </summary>
public sealed record FieldSchema(string Key, string Label, string Type, bool Required, string[]? Options = null, int? MaxLength = null,
    int? MinLength = null, string? Allowed = null, int? Digits = null, bool? Positive = null);
public sealed record UploadSchema(string Key, bool Multiple);
public sealed record RuleSchema(string Field, string NotAbove, string Message);

/// <summary>What one form (one submenu) accepts. Built from catalog.json, which is generated from the React app.</summary>
public sealed record FormSchema(string Menu, string Section, bool PerItem,
    IReadOnlyList<FieldSchema> Fields, IReadOnlyList<UploadSchema> Uploads, IReadOnlyList<RuleSchema> Rules);

public sealed record MenuInfo(string Id, string Name, string Icon, bool PerItem);
public sealed record DefaultItem(string Menu, string Slug, string Name, string? Icon, Dictionary<string, string> Details);

public sealed record Catalog(IReadOnlyList<MenuInfo> Menus, IReadOnlyList<FormSchema> Forms, FormSchema Custom, IReadOnlyList<DefaultItem> DefaultItems)
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { NumberHandling = JsonNumberHandling.AllowReadingFromString };

    public static Catalog Load()
    {
        using var stream = typeof(Catalog).Assembly.GetManifestResourceStream("catalog.json")
            ?? throw new InvalidOperationException("catalog.json is missing. Run: node tools/generate-catalog.mjs");
        return JsonSerializer.Deserialize<Catalog>(stream, Json)!;
    }
}

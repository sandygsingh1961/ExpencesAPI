using CoreAPI.Application.Common;

namespace CoreAPI.Application.Forms;

public interface IFormCatalog
{
    IReadOnlyList<MenuInfo> Menus { get; }
    IReadOnlyList<DefaultItem> DefaultItems { get; }
    bool IsMenu(string id);
    bool IsItemMenu(string id);
    /// <summary>Finds the form a record key belongs to ("home:vegetable", "vehicle:two-wheeler:petrol", "custom-17..."), or null.</summary>
    FormSchema? Resolve(string key);
}

public sealed class FormCatalog : IFormCatalog
{
    private readonly Catalog _catalog;
    private readonly Dictionary<(string Menu, string Section), FormSchema> _forms;
    private readonly Dictionary<string, MenuInfo> _menus;

    public FormCatalog() : this(Catalog.Load()) { }

    public FormCatalog(Catalog catalog)
    {
        _catalog = catalog;
        _forms = catalog.Forms.ToDictionary(f => (f.Menu, f.Section));
        _menus = catalog.Menus.ToDictionary(m => m.Id, StringComparer.Ordinal);
    }

    public IReadOnlyList<MenuInfo> Menus => _catalog.Menus;
    public IReadOnlyList<DefaultItem> DefaultItems => _catalog.DefaultItems;
    public bool IsMenu(string id) => _menus.ContainsKey(id);
    public bool IsItemMenu(string id) => _menus.TryGetValue(id, out var m) && m.PerItem;

    public FormSchema? Resolve(string key)
    {
        if (Patterns.CustomRegex().IsMatch(key)) return _catalog.Custom;
        var parts = key.Split(':');
        return parts.Length switch
        {
            2 when _forms.TryGetValue((parts[0], parts[1]), out var f) && !f.PerItem => f,
            3 when _forms.TryGetValue((parts[0], parts[2]), out var f) && f.PerItem && Patterns.SlugRegex().IsMatch(parts[1]) => f,
            _ => null,
        };
    }
}

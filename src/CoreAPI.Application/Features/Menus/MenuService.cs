using System.ComponentModel.DataAnnotations;
using CoreAPI.Application.Abstractions;
using CoreAPI.Application.Common;
using CoreAPI.Application.Forms;
using CoreAPI.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace CoreAPI.Application.Features.Menus;

public sealed record CreateMenuRequest(
    [RegularExpression(Patterns.Custom)] string? Id,
    [Required, StringLength(30, MinimumLength = 1)] string Name,
    string? Icon);
public sealed record UpdateMenuRequest([Required, StringLength(30, MinimumLength = 1)] string Name, string? Icon, bool? Hidden);
public sealed record MenuDto(string Id, string Name, string? Icon, bool Hidden)
{
    public static MenuDto From(MenuEntry m) => new(m.MenuKey, m.Name, m.Icon, m.Hidden);
}

public interface IMenuService
{
    Task<Result<IReadOnlyList<MenuDto>>> ListAsync(CancellationToken ct);
    Task<Result<MenuDto>> CreateAsync(CreateMenuRequest request, CancellationToken ct);
    Task<Result<MenuDto>> UpdateAsync(string id, UpdateMenuRequest request, CancellationToken ct);
    Task<Result> DeleteAsync(string id, CancellationToken ct);
}

/// <summary>The user's added menus ("custom-...") and the renames/hides of built-in menus and sections.</summary>
public sealed class MenuService(IAppDbContext db, ICurrentUser user, IFormCatalog catalog, TimeProvider clock,
    ILogger<MenuService> log) : IMenuService
{
    private const int MaxRows = 500;
    private IQueryable<MenuEntry> Mine => db.Menus.Where(m => m.UserId == user.Id);

    public async Task<Result<IReadOnlyList<MenuDto>>> ListAsync(CancellationToken ct) =>
        (await Mine.AsNoTracking().OrderBy(m => m.Id).ToListAsync(ct)).ConvertAll(MenuDto.From);

    public async Task<Result<MenuDto>> CreateAsync(CreateMenuRequest r, CancellationToken ct)
    {
        if (Check(r.Name, r.Icon) is { } bad) return bad;
        var id = r.Id ?? MenuEntry.CustomPrefix + clock.GetUtcNow().ToUnixTimeMilliseconds();
        if (await Mine.AnyAsync(m => m.MenuKey == id, ct)) return Error.Conflict("This menu already exists.");
        if (await NameTaken(r.Name, id, ct)) return Error.Validation("A menu with this name already exists.");
        if (await Mine.CountAsync(ct) >= MaxRows) return Error.Conflict("Too many menus.");

        var menu = new MenuEntry { UserId = user.Id, MenuKey = id, Name = r.Name.Trim(), Icon = Text.Clean(r.Icon) };
        db.Menus.Add(menu);
        await db.SaveChangesAsync(ct);
        log.LogInformation("User {UserId} added menu {MenuKey}", user.Id, id);
        return MenuDto.From(menu);
    }

    /// <summary>Custom menus must exist. For built-in menus and sections an override is created on first rename.</summary>
    public async Task<Result<MenuDto>> UpdateAsync(string id, UpdateMenuRequest r, CancellationToken ct)
    {
        if (!Patterns.KeyRegex().IsMatch(id)) return Error.Validation("Invalid id.");
        if (Check(r.Name, r.Icon) is { } bad) return bad;
        var menu = await Mine.FirstOrDefaultAsync(m => m.MenuKey == id, ct);
        var isCustom = Patterns.CustomRegex().IsMatch(id);
        if (menu is null && isCustom) return Error.NotFound();
        if (isCustom && await NameTaken(r.Name, id, ct)) return Error.Validation("A menu with this name already exists.");

        if (menu is null)
        {
            if (await Mine.CountAsync(ct) >= MaxRows) return Error.Conflict("Too many menus.");
            db.Menus.Add(menu = new MenuEntry { UserId = user.Id, MenuKey = id });
        }
        menu.Name = r.Name.Trim();
        menu.Icon = Text.Clean(r.Icon);
        if (r.Hidden is { } h) menu.Hidden = h;
        await db.SaveChangesAsync(ct);
        log.LogInformation("User {UserId} updated menu {MenuKey}", user.Id, id);
        return MenuDto.From(menu);
    }

    /// <summary>Deletes a custom menu and its records. Built-in menus cannot be deleted (hide them instead).</summary>
    public async Task<Result> DeleteAsync(string id, CancellationToken ct)
    {
        if (!Patterns.CustomRegex().IsMatch(id)) return Error.Validation("Only menus you added can be deleted.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (await Mine.Where(m => m.MenuKey == id).ExecuteDeleteAsync(ct) == 0) return Error.NotFound();
        var records = await db.Records.Where(r => r.UserId == user.Id && r.Key == id).ExecuteDeleteAsync(ct);
        await tx.CommitAsync(ct);
        log.LogInformation("User {UserId} deleted menu {MenuKey} and {Count} records", user.Id, id, records);
        return Result.Success();
    }

    private static Error? Check(string name, string? icon) =>
        Text.NameProblem(name, 30) is { } n ? Error.Validation(n)
        : !Text.IsSafeIcon(icon) ? Error.Validation("Invalid icon.") : null;

    // Unique, case-insensitive, among built-in menus and the user's own custom menus.
    private async Task<bool> NameTaken(string name, string exceptId, CancellationToken ct)
    {
        var n = name.Trim();
        if (catalog.Menus.Any(m => m.Name.Equals(n, StringComparison.OrdinalIgnoreCase))) return true;
        var lower = n.ToLower();
        return await Mine.AnyAsync(m => m.MenuKey != exceptId && m.MenuKey.StartsWith(MenuEntry.CustomPrefix) && m.Name.ToLower() == lower, ct);
    }
}

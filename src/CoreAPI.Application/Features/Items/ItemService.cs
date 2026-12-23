using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using System.Text.RegularExpressions;
using CoreAPI.Application.Abstractions;
using CoreAPI.Application.Common;
using CoreAPI.Application.Forms;
using CoreAPI.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace CoreAPI.Application.Features.Items;

public sealed record CreateItemRequest(
    [Required, RegularExpression(Patterns.Key)] string Menu,
    [Required, StringLength(60, MinimumLength = 1)] string Name,
    string? Icon, string? Image, Dictionary<string, string>? Details);

/// <summary>Partial update: a null field is left as it is. An empty Image removes the picture.</summary>
public sealed record UpdateItemRequest(string? Name, string? Icon, string? Image, Dictionary<string, string>? Details);

public sealed record ItemDto(string Id, string Menu, string Name, string? Icon, string? Image, RawJson Details)
{
    public static ItemDto From(Item i) => new(i.Slug, i.Menu, i.Name, i.Icon, i.Image, new RawJson(i.DetailsJson));
}

public interface IItemService
{
    Task<Result<IReadOnlyList<ItemDto>>> ListAsync(string menu, CancellationToken ct);
    Task<Result<ItemDto>> CreateAsync(CreateItemRequest request, CancellationToken ct);
    Task<Result<ItemDto>> UpdateAsync(string menu, string id, UpdateItemRequest request, CancellationToken ct);
    Task<Result> DeleteAsync(string menu, string id, CancellationToken ct);
}

public sealed partial class ItemService(IAppDbContext db, ICurrentUser user, IFormCatalog catalog, ILogger<ItemService> log) : IItemService
{
    private const int MaxItemsPerMenu = 50, MaxDetails = 20, MaxDetailLength = 100;
    [GeneratedRegex(@"^[A-Za-z][A-Za-z0-9_]{0,29}$")] private static partial Regex DetailKey();

    private IQueryable<Item> Mine => db.Items.Where(i => i.UserId == user.Id);

    public async Task<Result<IReadOnlyList<ItemDto>>> ListAsync(string menu, CancellationToken ct)
    {
        if (!catalog.IsItemMenu(menu)) return Error.Validation("This menu has no items.");
        var rows = await Mine.AsNoTracking().Where(i => i.Menu == menu).OrderBy(i => i.Id).ToListAsync(ct);
        return rows.ConvertAll(ItemDto.From);
    }

    public async Task<Result<ItemDto>> CreateAsync(CreateItemRequest r, CancellationToken ct)
    {
        if (!catalog.IsItemMenu(r.Menu)) return Error.Validation("This menu has no items.");
        var problem = Problems(r.Name, r.Icon, r.Image, r.Details);
        if (problem is not null) return problem;
        if (await Mine.CountAsync(i => i.Menu == r.Menu, ct) >= MaxItemsPerMenu) return Error.Conflict("Too many items in this menu.");

        var item = new Item
        {
            UserId = user.Id, Menu = r.Menu, Slug = "i-" + Guid.NewGuid().ToString("N")[..8],
            Name = r.Name.Trim(), Icon = Text.Clean(r.Icon), Image = Text.Clean(r.Image),
            DetailsJson = JsonSerializer.Serialize(r.Details ?? []),
        };
        db.Items.Add(item);
        await db.SaveChangesAsync(ct);
        log.LogInformation("User {UserId} created item {Menu}/{Slug}", user.Id, item.Menu, item.Slug);
        return ItemDto.From(item);
    }

    public async Task<Result<ItemDto>> UpdateAsync(string menu, string id, UpdateItemRequest r, CancellationToken ct)
    {
        var item = await Mine.FirstOrDefaultAsync(i => i.Menu == menu && i.Slug == id, ct);
        if (item is null) return Error.NotFound();
        var problem = Problems(r.Name ?? item.Name, r.Icon, r.Image, r.Details);
        if (problem is not null) return problem;

        if (r.Name is not null) item.Name = r.Name.Trim();
        if (r.Icon is not null) item.Icon = Text.Clean(r.Icon);
        if (r.Image is not null) item.Image = Text.Clean(r.Image);   // "" clears it
        if (r.Details is not null) item.DetailsJson = JsonSerializer.Serialize(r.Details);
        await db.SaveChangesAsync(ct);
        log.LogInformation("User {UserId} updated item {Menu}/{Slug}", user.Id, menu, id);
        return ItemDto.From(item);
    }

    /// <summary>Deletes the item together with all its records (keys "{menu}:{id}:...").</summary>
    public async Task<Result> DeleteAsync(string menu, string id, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var deleted = await Mine.Where(i => i.Menu == menu && i.Slug == id).ExecuteDeleteAsync(ct);
        if (deleted == 0) return Error.NotFound();
        var prefix = $"{menu}:{id}:";
        var recordIds = await db.Records.Where(r => r.UserId == user.Id && r.Key.StartsWith(prefix)).Select(r => r.Id).ToListAsync(ct);
        var records = await db.Records.Where(r => r.UserId == user.Id && r.Key.StartsWith(prefix)).ExecuteDeleteAsync(ct);
        await Records.WalletLedger.RefundAsync(db, user.Id, recordIds, ct);   // the item's purchases are gone: give the money back
        await tx.CommitAsync(ct);
        log.LogInformation("User {UserId} deleted item {Menu}/{Slug} and {Count} records", user.Id, menu, id, records);
        return Result.Success();
    }

    private static Error? Problems(string name, string? icon, string? image, Dictionary<string, string>? details)
    {
        var fields = new Dictionary<string, string[]>();
        if (Text.NameProblem(name, 60) is { } n) fields["name"] = [n];
        if (!Text.IsSafeIcon(icon)) fields["icon"] = ["Invalid icon."];
        if (!string.IsNullOrEmpty(image) && !ImageData.IsValid(image)) fields["image"] = ["Only a JPEG or PNG image is allowed."];
        if (details is not null && (details.Count > MaxDetails
            || details.Any(d => !DetailKey().IsMatch(d.Key) || d.Value is null || d.Value.Length > MaxDetailLength || Text.HasControl(d.Value))))
            fields["details"] = ["Invalid details."];
        return fields.Count > 0 ? Error.Validation(fields) : null;
    }
}

using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using CoreAPI.Application.Abstractions;
using CoreAPI.Application.Common;
using CoreAPI.Application.Forms;
using CoreAPI.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace CoreAPI.Application.Features.Records;

public sealed record CreateRecordRequest([Required, RegularExpression(Patterns.Key)] string Key, JsonElement Data);
public sealed record UpdateRecordRequest(JsonElement Data);
public sealed record RecordDto(int Id, string Key, RawJson Data, DateTime CreatedAt)
{
    public static RecordDto From(RecordEntry r) => new(r.Id, r.Key, new RawJson(r.DataJson), r.CreatedAt);
}

public interface IRecordService
{
    Task<Result<IReadOnlyList<RecordDto>>> ListAsync(string key, CancellationToken ct);
    Task<Result<RecordDto>> CreateAsync(CreateRecordRequest request, CancellationToken ct);
    Task<Result<RecordDto>> UpdateAsync(int id, UpdateRecordRequest request, CancellationToken ct);
    Task<Result> DeleteAsync(int id, CancellationToken ct);
    Task<Result> DeleteByKeyAsync(string key, CancellationToken ct);
}

public sealed class RecordService(IAppDbContext db, ICurrentUser user, IFormCatalog catalog, IFormValidator validator,
    ILogger<RecordService> log) : IRecordService
{
    private const int MaxEntriesPerForm = 5_000;

    // Every query starts here, so a user can never see or touch another user's rows.
    private IQueryable<RecordEntry> Mine => db.Records.Where(r => r.UserId == user.Id);

    public async Task<Result<IReadOnlyList<RecordDto>>> ListAsync(string key, CancellationToken ct)
    {
        if (!Patterns.KeyRegex().IsMatch(key)) return Error.Validation("Invalid key.");
        var rows = await Mine.AsNoTracking().Where(r => r.Key == key)
            .OrderByDescending(r => r.CreatedAt).ThenByDescending(r => r.Id).Take(MaxEntriesPerForm).ToListAsync(ct);
        return rows.ConvertAll(RecordDto.From);
    }

    public async Task<Result<RecordDto>> CreateAsync(CreateRecordRequest request, CancellationToken ct)
    {
        var data = Check(request.Key, request.Data);
        if (!data.IsSuccess) return data.Error!;
        if (await Mine.CountAsync(r => r.Key == request.Key, ct) >= MaxEntriesPerForm) return Error.Conflict("Too many entries for this form.");

        // One debit per purchase: a second one for the same refId would take the money twice.
        if (request.Key == WalletLedger.Key && WalletLedger.DebitRef(data.Value.Value) is { } refId
            && await HasDebitFor(refId, null, ct)) return Error.Conflict("This purchase is already debited from the wallet.");

        var entry = new RecordEntry { UserId = user.Id, Key = request.Key, DataJson = data.Value.Value };
        db.Records.Add(entry);
        await db.SaveChangesAsync(ct);
        log.LogInformation("User {UserId} created record {RecordId} in {Key}", user.Id, entry.Id, entry.Key);
        return RecordDto.From(entry);
    }

    public async Task<Result<RecordDto>> UpdateAsync(int id, UpdateRecordRequest request, CancellationToken ct)
    {
        var entry = await Mine.FirstOrDefaultAsync(r => r.Id == id, ct);
        if (entry is null) return Error.NotFound(); // also the answer for someone else's id
        var data = Check(entry.Key, request.Data);
        if (!data.IsSuccess) return data.Error!;

        // A debit must not move to another purchase's refId either.
        if (entry.Key == WalletLedger.Key && WalletLedger.DebitRef(data.Value.Value) is { } refId
            && await HasDebitFor(refId, id, ct)) return Error.Conflict("This purchase is already debited from the wallet.");

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        entry.DataJson = data.Value.Value;
        await db.SaveChangesAsync(ct);
        // The purchase was changed so that it no longer comes out of a balance (Pending, Credit Card, no amount ...): give the money back.
        var refunded = !WalletLedger.Qualifies(entry.DataJson) ? await WalletLedger.RefundAsync(db, user.Id, [entry.Id], ct) : 0;
        await tx.CommitAsync(ct);
        log.LogInformation("User {UserId} updated record {RecordId}{Refund}", user.Id, id, refunded > 0 ? " and refunded its wallet debit" : "");
        return RecordDto.From(entry);
    }

    public async Task<Result> DeleteAsync(int id, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var deleted = await Mine.Where(r => r.Id == id).ExecuteDeleteAsync(ct);
        if (deleted == 0) return Error.NotFound();
        var refunded = await WalletLedger.RefundAsync(db, user.Id, [id], ct);   // the purchase is gone: give the money back
        await tx.CommitAsync(ct);
        log.LogInformation("User {UserId} deleted record {RecordId}{Refund}", user.Id, id, refunded > 0 ? " and refunded its wallet debit" : "");
        return Result.Success();
    }

    public async Task<Result> DeleteByKeyAsync(string key, CancellationToken ct)
    {
        if (!Patterns.KeyRegex().IsMatch(key)) return Error.Validation("Invalid key.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var ids = await Mine.Where(r => r.Key == key).Select(r => r.Id).ToListAsync(ct);
        var n = await Mine.Where(r => r.Key == key).ExecuteDeleteAsync(ct);
        if (key != WalletLedger.Key) await WalletLedger.RefundAsync(db, user.Id, ids, ct);
        await tx.CommitAsync(ct);
        log.LogInformation("User {UserId} deleted all {Count} records of {Key}", user.Id, n, key);
        return Result.Success();
    }

    private async Task<bool> HasDebitFor(string refId, int? exceptId, CancellationToken ct)
    {
        var lines = await Mine.AsNoTracking().Where(r => r.Key == WalletLedger.Key && r.Id != exceptId)
            .Select(r => r.DataJson).ToListAsync(ct);
        return lines.Any(j => WalletLedger.DebitRef(j) == refId);
    }

    private Result<RawJson> Check(string key, JsonElement data) =>
        catalog.Resolve(key) is { } form ? validator.Validate(form, data) : Error.Validation("Unknown form key.");
}

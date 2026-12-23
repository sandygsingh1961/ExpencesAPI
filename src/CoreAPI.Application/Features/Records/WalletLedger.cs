using System.Text.Json;
using CoreAPI.Application.Abstractions;
using CoreAPI.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace CoreAPI.Application.Features.Records;

/// <summary>
/// The wallet keeps its ledger as ordinary records under the key "wallet:ledger". A purchase paid from a balance has one
/// "debit" line whose refId is the purchase's record id; money the user adds is a "credit". The server keeps that tidy:
/// one debit per purchase, and the money goes back when the purchase is deleted or no longer counts.
/// </summary>
public static class WalletLedger
{
    public const string Key = "wallet:ledger";
    private static readonly string[] BankModes = ["UPI", "NetBanking", "Cheque"];   // Credit Card is borrowed money, not a balance

    /// <summary>The debit's refId when <paramref name="data"/> is a ledger debit that names a purchase, otherwise null.</summary>
    public static string? DebitRef(string ledgerJson)
    {
        try
        {
            using var doc = JsonDocument.Parse(ledgerJson);
            var o = doc.RootElement;
            if (o.ValueKind != JsonValueKind.Object) return null;
            var isDebit = o.TryGetProperty("kind", out var k) && k.ValueKind == JsonValueKind.String && k.GetString() == "debit";
            return isDebit && o.TryGetProperty("refId", out var r) && r.ValueKind == JsonValueKind.String && r.GetString() is { Length: > 0 } id ? id : null;
        }
        catch (JsonException) { return null; }
    }

    /// <summary>Does this purchase still come out of a balance? Same rule as the app: paid (when a status is given), by Cash, UPI, NetBanking or Cheque, amount above 0.</summary>
    public static bool Qualifies(string purchaseJson)
    {
        try
        {
            using var doc = JsonDocument.Parse(purchaseJson);
            var o = doc.RootElement;
            string? Text(string name) => o.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
            if (Text("payment") is { Length: > 0 } pay && pay != "Paid") return false;
            var mode = Text("mode");
            if (mode != "Cash" && !BankModes.Contains(mode)) return false;
            return o.TryGetProperty("amount", out var a) && a.ValueKind == JsonValueKind.Number && a.TryGetDecimal(out var n) && n > 0;
        }
        catch (JsonException) { return false; }
    }

    /// <summary>Ids of the user's debit lines that belong to any of the given purchases.</summary>
    public static async Task<List<int>> DebitIdsFor(IAppDbContext db, int userId, IReadOnlyCollection<int> purchaseIds, CancellationToken ct)
    {
        if (purchaseIds.Count == 0) return [];
        var wanted = purchaseIds.Select(i => i.ToString()).ToHashSet();
        var lines = await db.Records.AsNoTracking().Where(r => r.UserId == userId && r.Key == Key)
            .Select(r => new { r.Id, r.DataJson }).ToListAsync(ct);
        return lines.Where(l => DebitRef(l.DataJson) is { } id && wanted.Contains(id)).Select(l => l.Id).ToList();
    }

    /// <summary>Gives the money back: removes the debit lines of the given purchases. Call inside the transaction that deletes them.</summary>
    public static async Task<int> RefundAsync(IAppDbContext db, int userId, IReadOnlyCollection<int> purchaseIds, CancellationToken ct)
    {
        var ids = await DebitIdsFor(db, userId, purchaseIds, ct);
        return ids.Count == 0 ? 0 : await db.Records.Where(r => r.UserId == userId && ids.Contains(r.Id)).ExecuteDeleteAsync(ct);
    }
}

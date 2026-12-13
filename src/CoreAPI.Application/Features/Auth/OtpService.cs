using System.Security.Cryptography;
using CoreAPI.Application.Abstractions;
using CoreAPI.Application.Common;
using CoreAPI.Application.Options;
using CoreAPI.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace CoreAPI.Application.Features.Auth;

public interface IOtpService
{
    /// <summary>Creates a code for this number, stores its hash, and emails it to <paramref name="email"/>.</summary>
    Task<Result> IssueAsync(string mobile, OtpPurpose purpose, string email, CancellationToken ct);
    /// <summary>Checks and consumes the code. Returns the email it was sent to, or null when it is wrong, expired, used or locked.</summary>
    Task<string?> VerifyAsync(string mobile, OtpPurpose purpose, string otp, CancellationToken ct);
}

/// <summary>One live OTP per number and purpose: random, stored hashed, expires, limited tries, single use.</summary>
public sealed class OtpService(IAppDbContext db, IOtpSender sender, ISecretHasher hasher, TimeProvider clock,
    IOptions<OtpOptions> options, ILogger<OtpService> log) : IOtpService
{
    private readonly OtpOptions _o = options.Value;

    public async Task<Result> IssueAsync(string mobile, OtpPurpose purpose, string email, CancellationToken ct)
    {
        var now = clock.UtcNow();
        var hourAgo = now.AddHours(-1);
        var recent = await db.OtpCodes.AsNoTracking()
            .Where(c => c.CreatedAt > hourAgo && (c.Email == email || c.Mobile == mobile))
            .Select(c => new { c.Mobile, c.Email, c.Purpose, c.CreatedAt }).ToListAsync(ct);

        // Per number and per address: a short pause between codes, and a cap per hour so nobody can flood an inbox.
        var gap = TimeSpan.FromSeconds(_o.ResendSeconds);
        if (recent.Any(c => (c.Email == email || (c.Mobile == mobile && c.Purpose == purpose)) && now - c.CreatedAt < gap))
            return Error.TooManyRequests($"Please wait {_o.ResendSeconds} seconds before asking for another OTP.");
        if (recent.Count(c => c.Email == email) >= _o.MaxPerHour)
            return Error.TooManyRequests("Too many OTP requests for this email. Please try again later.");

        var otp = RandomNumberGenerator.GetInt32(100_000, 1_000_000).ToString(); // cryptographically secure
        await db.OtpCodes.Where(c => c.Mobile == mobile && c.Purpose == purpose && !c.Used)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.Used, true), ct);        // only the newest code works
        var code = new OtpCode { Mobile = mobile, Email = email, Purpose = purpose, CodeHash = hasher.Hash(otp), CreatedAt = now, ExpiresAt = now.AddMinutes(_o.ExpiryMinutes) };
        db.OtpCodes.Add(code);
        await db.SaveChangesAsync(ct);

        try { await sender.SendOtpAsync(email, otp, ct); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogError(ex, "Could not send OTP email to {Email}", Mask.Email(email));
            db.OtpCodes.Remove(code);                 // an unsent code must not block the next try
            await db.SaveChangesAsync(ct);
            return Error.Unavailable("Could not send the OTP email. Please try again in a moment.");
        }
        log.LogInformation("OTP emailed to {Email} for {Purpose} (mobile {Mobile})", Mask.Email(email), purpose, Mask.Mobile(mobile));
        return Result.Success();
    }

    public async Task<string?> VerifyAsync(string mobile, OtpPurpose purpose, string otp, CancellationToken ct)
    {
        var now = clock.UtcNow();
        var code = await db.OtpCodes.AsNoTracking()
            .Where(c => c.Mobile == mobile && c.Purpose == purpose && !c.Used && c.ExpiresAt > now)
            .OrderByDescending(c => c.CreatedAt).Select(c => new { c.Id, c.CodeHash, c.Email }).FirstOrDefaultAsync(ct);
        if (code is null) return null;

        // Count the try first, atomically, so parallel guesses cannot exceed the limit.
        var counted = await db.OtpCodes.Where(c => c.Id == code.Id && !c.Used && c.Attempts < _o.MaxAttempts)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.Attempts, c => c.Attempts + 1), ct);
        if (counted == 0 || !hasher.Verify(otp, code.CodeHash)) return null;

        // Single use: only one request can flip Used from false to true.
        var used = await db.OtpCodes.Where(c => c.Id == code.Id && !c.Used)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.Used, true), ct);
        return used == 1 ? code.Email : null;
    }
}

using System.Text.Json;
using CoreAPI.Application.Abstractions;
using CoreAPI.Application.Common;
using CoreAPI.Application.Forms;
using CoreAPI.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace CoreAPI.Application.Features.Auth;

public interface IAuthService
{
    Task<Result<OtpSentResponse>> SendOtpAsync(OtpRequest request, CancellationToken ct);
    Task<Result<AuthResult>> LoginAsync(LoginRequest request, CancellationToken ct);
    Task<Result<AuthResult>> RegisterAsync(RegisterRequest request, CancellationToken ct);
}

public sealed class AuthService(IAppDbContext db, IOtpService otp, ITokenService tokens, IFormCatalog catalog,
    TimeProvider clock, ILogger<AuthService> log) : IAuthService
{
    public async Task<Result<OtpSentResponse>> SendOtpAsync(OtpRequest r, CancellationToken ct)
    {
        var registering = r.Purpose == "register";
        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Mobile == r.Mobile, ct);
        // The app shows clear messages, which reveals whether a number is registered. Accepted trade-off (this endpoint is
        // rate limited); answer the same way in both cases if you would rather not reveal that.
        if (registering && user is not null) return Error.Conflict("This number is already registered.");
        if (!registering && user is null) return Error.NotFound("Number not registered. Please sign up first.");

        string email;
        if (registering)
        {
            if (Emails.Normalize(r.Email) is not { } e) return Error.Validation("Enter a valid email address.");
            if (await db.Users.AnyAsync(u => u.Email == e, ct)) return Error.Conflict("This email is already registered.");
            email = e;
        }
        else email = user!.Email;                                // login: always the address saved at registration

        var issued = await otp.IssueAsync(r.Mobile, registering ? OtpPurpose.Register : OtpPurpose.Login, email, ct);
        return issued.IsSuccess ? new OtpSentResponse(Mask.Email(email)) : issued.Error!;
    }

    public async Task<Result<AuthResult>> LoginAsync(LoginRequest r, CancellationToken ct)
    {
        if (await otp.VerifyAsync(r.Mobile, OtpPurpose.Login, r.Otp, ct) is null) return BadOtp("Login", r.Mobile);
        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Mobile == r.Mobile, ct);
        if (user is null) return Error.NotFound("Number not registered.");
        log.LogInformation("Login success for user {UserId}", user.Id);
        return SignIn(user);
    }

    public async Task<Result<AuthResult>> RegisterAsync(RegisterRequest r, CancellationToken ct)
    {
        if (await db.Users.AnyAsync(u => u.Mobile == r.Mobile, ct)) return Error.Conflict("This number is already registered.");
        // The code was sent to the address typed when it was requested; registering with any other address is refused.
        var email = Emails.Normalize(r.Email);
        if (email is null) return Error.Validation("Enter a valid email address.");
        if (await db.Users.AnyAsync(u => u.Email == email, ct)) return Error.Conflict("This email is already registered.");
        if (await otp.VerifyAsync(r.Mobile, OtpPurpose.Register, r.Otp, ct) != email) return BadOtp("Register", r.Mobile);

        var now = clock.UtcNow();
        var user = new User { Name = r.Name.Trim(), Mobile = r.Mobile, Email = email, JoinedAt = now };
        db.Users.Add(user);
        // Every new user starts with the app's default vehicles, flats, family members and children.
        foreach (var d in catalog.DefaultItems)
            db.Items.Add(new Item { User = user, Menu = d.Menu, Slug = d.Slug, Name = d.Name, Icon = d.Icon, DetailsJson = JsonSerializer.Serialize(d.Details) });
        try { await db.SaveChangesAsync(ct); } // one save = user and default items together, or nothing
        catch (DbUpdateException) { return Error.Conflict("This number or email is already registered."); } // race on the unique index
        log.LogInformation("Registered user {UserId}", user.Id);
        return SignIn(user);
    }

    private Result<AuthResult> SignIn(User u) => new AuthResult(new UserDto(u.Name, u.Mobile, u.Email, u.JoinedAt), tokens.Create(u));

    private Error BadOtp(string what, string mobile)
    {
        log.LogWarning("{What} failed (bad or expired OTP) for {Mobile}", what, Mask.Mobile(mobile));
        return Error.Unauthorized("Incorrect or expired OTP.");
    }
}

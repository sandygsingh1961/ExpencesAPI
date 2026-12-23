using CoreAPI.Application.Common;
using CoreAPI.Application.Features.Auth;
using CoreAPI.Domain.Entities;
using CoreAPI.Tests.Support;
using Microsoft.EntityFrameworkCore;

namespace CoreAPI.Tests;

/// <summary>Module: Authentication - OTP issue/verify, register (user + default items), login, limits.</summary>
public class AuthModuleTests
{
    private const string Mobile = "9876543210", Email = "Sandy@Gmail.com";

    private static async Task<string> RegisterOtp(TestDb t, string mobile = Mobile, string email = Email)
    {
        var r = await t.Auth().SendOtpAsync(new(mobile, "register", email), default);
        Assert.True(r.IsSuccess, r.Error?.Message);
        return t.Sender.LastOtp;
    }

    [Fact]
    public async Task Send_register_otp_inserts_a_hashed_code_and_emails_the_plain_one()
    {
        using var t = new TestDb();
        var r = await t.Auth().SendOtpAsync(new(Mobile, "register", Email), default);
        Assert.Equal("s***@gmail.com", r.Value!.SentTo);
        Assert.Single(t.Sender.Sent);
        Assert.Equal("sandy@gmail.com", t.Sender.Sent[0].Email);
        await using var db = t.NewContext();
        var row = await db.OtpCodes.AsNoTracking().SingleAsync();
        Assert.Equal((Mobile, "sandy@gmail.com", OtpPurpose.Register, false, 0), (row.Mobile, row.Email, row.Purpose, row.Used, row.Attempts));
        Assert.Equal(32, row.CodeHash.Length);
        Assert.DoesNotContain(t.Sender.LastOtp, Convert.ToHexString(row.CodeHash));
        Assert.Equal(row.CreatedAt.AddMinutes(5), row.ExpiresAt);
        Assert.Matches(@"^\d{6}$", t.Sender.LastOtp);
    }

    [Fact]
    public async Task Register_creates_the_user_and_the_default_items_in_the_database()
    {
        using var t = new TestDb();
        var otp = await RegisterOtp(t);
        var r = await t.Auth().RegisterAsync(new("  Sandy  ", Mobile, Email, otp), default);
        Assert.True(r.IsSuccess, r.Error?.Message);
        Assert.False(string.IsNullOrEmpty(r.Value!.Token.Value));
        await using var db = t.NewContext();
        var user = await db.Users.AsNoTracking().SingleAsync();
        Assert.Equal(("Sandy", Mobile, "sandy@gmail.com"), (user.Name, user.Mobile, user.Email));
        var items = await db.Items.AsNoTracking().ToListAsync();
        Assert.Equal(TestDb.Catalog.DefaultItems.Count, items.Count);
        Assert.All(items, i => Assert.Equal(user.Id, i.UserId));
        Assert.Contains(items, i => i.Menu == "vehicle" && i.Slug == "four-wheeler");
        Assert.True((await db.OtpCodes.AsNoTracking().SingleAsync()).Used);
    }

    [Fact]
    public async Task Register_fails_with_a_wrong_expired_used_or_other_email_otp_and_inserts_no_user()
    {
        using var t = new TestDb();
        var otp = await RegisterOtp(t);
        var wrong = otp == "111111" ? "222222" : "111111";
        Assert.Equal(ErrorType.Unauthorized, (await t.Auth().RegisterAsync(new("S", Mobile, Email, wrong), default)).Error!.Type);
        Assert.Equal(ErrorType.Unauthorized, (await t.Auth().RegisterAsync(new("S", Mobile, "other@gmail.com", otp), default)).Error!.Type); // code was sent to another address
        t.Clock.Advance(TimeSpan.FromMinutes(6));
        Assert.Equal(ErrorType.Unauthorized, (await t.Auth().RegisterAsync(new("S", Mobile, Email, otp), default)).Error!.Type);          // expired
        await using var db = t.NewContext();
        Assert.Equal((0, 0), (await db.Users.CountAsync(), await db.Items.CountAsync()));
    }

    [Fact]
    public async Task An_otp_works_only_once()
    {
        using var t = new TestDb();
        var otp = await RegisterOtp(t);
        Assert.True((await t.Auth().RegisterAsync(new("S", Mobile, Email, otp), default)).IsSuccess);
        Assert.False((await t.Auth().RegisterAsync(new("S", Mobile, Email, otp), default)).IsSuccess);
    }

    [Fact]
    public async Task Otp_is_locked_after_the_maximum_wrong_tries_even_for_the_right_code()
    {
        using var t = new TestDb();
        var otp = await RegisterOtp(t);
        var wrong = otp == "111111" ? "222222" : "111111";
        for (var i = 0; i < t.OtpSettings.MaxAttempts; i++)
            await t.Auth().RegisterAsync(new("S", Mobile, Email, wrong), default);
        Assert.False((await t.Auth().RegisterAsync(new("S", Mobile, Email, otp), default)).IsSuccess);
        await using var db = t.NewContext();
        Assert.Equal(0, await db.Users.CountAsync());
    }

    [Fact]
    public async Task A_new_code_replaces_the_old_one()
    {
        using var t = new TestDb();
        var first = await RegisterOtp(t);
        t.Clock.Advance(TimeSpan.FromSeconds(31));
        var second = await RegisterOtp(t);
        if (first != second) Assert.False((await t.Auth().RegisterAsync(new("S", Mobile, Email, first), default)).IsSuccess);
        Assert.True((await t.Auth().RegisterAsync(new("S", Mobile, Email, second), default)).IsSuccess);
    }

    [Fact]
    public async Task Resend_within_the_gap_and_too_many_per_hour_are_blocked()
    {
        using var t = new TestDb();
        await RegisterOtp(t);
        Assert.Equal(ErrorType.TooManyRequests, (await t.Auth().SendOtpAsync(new(Mobile, "register", Email), default)).Error!.Type);
        for (var i = 1; i < t.OtpSettings.MaxPerHour; i++) { t.Clock.Advance(TimeSpan.FromSeconds(31)); await RegisterOtp(t); }
        t.Clock.Advance(TimeSpan.FromSeconds(31));
        Assert.Equal(ErrorType.TooManyRequests, (await t.Auth().SendOtpAsync(new(Mobile, "register", Email), default)).Error!.Type);
        await using var db = t.NewContext();
        Assert.Equal(t.OtpSettings.MaxPerHour, await db.OtpCodes.CountAsync());
    }

    [Fact]
    public async Task Failed_email_delivery_removes_the_code_so_the_user_can_retry_at_once()
    {
        using var t = new TestDb();
        t.Sender.Fail = true;
        var r = await t.Auth().SendOtpAsync(new(Mobile, "register", Email), default);
        Assert.Equal(ErrorType.Unavailable, r.Error!.Type);
        await using (var db = t.NewContext()) Assert.Equal(0, await db.OtpCodes.CountAsync());
        t.Sender.Fail = false;
        Assert.True((await t.Auth().SendOtpAsync(new(Mobile, "register", Email), default)).IsSuccess);
    }

    [Fact]
    public async Task Register_otp_for_an_existing_mobile_or_email_and_a_bad_email_are_rejected()
    {
        using var t = new TestDb();
        t.AddUser(Mobile, "sandy@gmail.com");
        Assert.Equal(ErrorType.Conflict, (await t.Auth().SendOtpAsync(new(Mobile, "register", "new@x.com"), default)).Error!.Type);
        Assert.Equal(ErrorType.Conflict, (await t.Auth().SendOtpAsync(new("9123456780", "register", "SANDY@gmail.com"), default)).Error!.Type);
        Assert.Equal(ErrorType.Validation, (await t.Auth().SendOtpAsync(new("9123456780", "register", "not-an-email"), default)).Error!.Type);
        Assert.Equal(ErrorType.Validation, (await t.Auth().SendOtpAsync(new("9123456780", "register", null), default)).Error!.Type);
        Assert.Empty(t.Sender.Sent);
    }

    [Fact]
    public async Task Login_for_an_unknown_number_is_NotFound_and_sends_nothing()
    {
        using var t = new TestDb();
        Assert.Equal(ErrorType.NotFound, (await t.Auth().SendOtpAsync(new(Mobile, "login", null), default)).Error!.Type);
        Assert.Empty(t.Sender.Sent);
    }

    [Fact]
    public async Task Login_sends_the_code_to_the_saved_email_and_signs_in()
    {
        using var t = new TestDb();
        await t.Auth().RegisterAsync(new("S", Mobile, Email, await RegisterOtp(t)), default);
        t.Clock.Advance(TimeSpan.FromSeconds(31));
        var sent = await t.Auth().SendOtpAsync(new(Mobile, "login", "attacker@evil.com"), default);   // a typed address is ignored
        Assert.True(sent.IsSuccess);
        Assert.Equal("sandy@gmail.com", t.Sender.Sent[^1].Email);
        var login = await t.Auth().LoginAsync(new(Mobile, t.Sender.LastOtp), default);
        Assert.True(login.IsSuccess);
        Assert.Equal("S", login.Value!.User.Name);
    }

    [Fact]
    public async Task Login_with_a_register_code_or_a_wrong_code_fails()
    {
        using var t = new TestDb();
        var regOtp = await RegisterOtp(t);
        await t.Auth().RegisterAsync(new("S", Mobile, Email, regOtp), default);
        Assert.False((await t.Auth().LoginAsync(new(Mobile, regOtp), default)).IsSuccess);          // used / wrong purpose
        t.Clock.Advance(TimeSpan.FromSeconds(31));
        await t.Auth().SendOtpAsync(new(Mobile, "login", null), default);
        var wrong = t.Sender.LastOtp == "111111" ? "222222" : "111111";
        Assert.False((await t.Auth().LoginAsync(new(Mobile, wrong), default)).IsSuccess);
    }

    [Fact]
    public async Task Duplicate_mobile_or_email_cannot_be_inserted_directly()
    {
        using var t = new TestDb();
        t.AddUser(Mobile, "a@x.com");
        Assert.ThrowsAny<Exception>(() => t.AddUser(Mobile, "b@x.com"));
        Assert.ThrowsAny<Exception>(() => t.AddUser("9123456780", "a@x.com"));
        await using var db = t.NewContext();
        Assert.Equal(1, await db.Users.CountAsync());
    }

    // The request records put their rules on constructor parameters (ASP.NET checks them there), so check them the same way.
    private static bool Valid<T>(params object?[] args) where T : class
    {
        var ctor = typeof(T).GetConstructors()[0];
        var ok = true;
        foreach (var p in ctor.GetParameters())
        {
            var value = args[p.Position];
            var ctx = new System.ComponentModel.DataAnnotations.ValidationContext(new object()) { MemberName = p.Name, DisplayName = p.Name };
            ok &= System.ComponentModel.DataAnnotations.Validator.TryValidateValue(value!, ctx, [],
                p.GetCustomAttributes(typeof(System.ComponentModel.DataAnnotations.ValidationAttribute), true).Cast<System.ComponentModel.DataAnnotations.ValidationAttribute>());
        }
        return ok;
    }

    [Fact]
    public void Dto_validation_rejects_bad_mobile_otp_and_purpose()
    {
        Assert.True(Valid<OtpRequest>("9876543210", "login", null));
        Assert.False(Valid<OtpRequest>("1234567890", "login", null));    // must start 6-9
        Assert.False(Valid<OtpRequest>("98765", "login", null));
        Assert.False(Valid<OtpRequest>("9876543210", "hack", null));
        Assert.False(Valid<OtpRequest>(null, "login", null));
        Assert.True(Valid<LoginRequest>("9876543210", "123456"));
        Assert.False(Valid<LoginRequest>("9876543210", "12345"));
        Assert.False(Valid<LoginRequest>("9876543210", "12345a"));
        Assert.False(Valid<RegisterRequest>("", "9876543210", "a@b.com", "123456"));
        Assert.False(Valid<RegisterRequest>(new string('x', 101), "9876543210", "a@b.com", "123456"));
        Assert.True(Valid<RegisterRequest>("Sandy", "9876543210", "a@b.com", "123456"));
    }
}

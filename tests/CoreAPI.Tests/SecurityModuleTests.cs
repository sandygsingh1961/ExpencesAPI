using System.IdentityModel.Tokens.Jwt;
using CoreAPI.Application.Options;
using CoreAPI.Domain.Entities;
using CoreAPI.Infrastructure.Security;
using CoreAPI.Tests.Support;
using Microsoft.Extensions.Options;

namespace CoreAPI.Tests;

/// <summary>Module: Security - JWT session token and the OTP hasher.</summary>
public class SecurityModuleTests
{
    private static JwtOptions Jwt(int hours = 12) => new() { Key = new string('k', 40), Issuer = "expences", Audience = "app", SessionHours = hours };

    [Fact]
    public void Token_carries_the_user_id_issuer_audience_and_expires_after_the_session_hours()
    {
        var clock = new FakeClock(new DateTimeOffset(2026, 12, 22, 10, 0, 0, TimeSpan.Zero));
        var token = new TokenService(Options.Create(Jwt(12)), clock).Create(new User { Id = 42 });
        var jwt = new JwtSecurityTokenHandler().ReadJwtToken(token.Value);
        Assert.Equal("42", jwt.Claims.Single(c => c.Type == "uid").Value);
        Assert.Equal(("expences", "app"), (jwt.Issuer, jwt.Audiences.Single()));
        Assert.Equal(clock.GetUtcNow().AddHours(12), token.ExpiresAt);
    }

    [Fact]
    public void Two_tokens_for_one_user_are_different()
    {
        var s = new TokenService(Options.Create(Jwt()), TimeProvider.System);
        Assert.NotEqual(s.Create(new User { Id = 1 }).Value, s.Create(new User { Id = 1 }).Value);
    }

    [Fact]
    public void Hasher_verifies_only_the_same_value_and_depends_on_the_key()
    {
        var h = new SecretHasher(Options.Create(Jwt()));
        var hash = h.Hash("123456");
        Assert.True(h.Verify("123456", hash));
        Assert.False(h.Verify("123457", hash));
        Assert.NotEqual(hash, new SecretHasher(Options.Create(new JwtOptions { Key = new string('z', 40), Issuer = "a", Audience = "b" })).Hash("123456"));
    }

    [Fact]
    public void Jwt_settings_reject_a_short_key()
    {
        var ctx = new System.ComponentModel.DataAnnotations.ValidationContext(new JwtOptions { Key = "short", Issuer = "a", Audience = "b" });
        Assert.False(System.ComponentModel.DataAnnotations.Validator.TryValidateObject(ctx.ObjectInstance, ctx, [], true));
    }
}

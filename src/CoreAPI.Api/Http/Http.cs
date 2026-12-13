using System.Security.Claims;
using CoreAPI.Application.Abstractions;
using CoreAPI.Application.Options;
using CoreAPI.Infrastructure.Security;
using Microsoft.Extensions.Options;

namespace CoreAPI.Api.Http;

public sealed class CurrentUser(IHttpContextAccessor accessor) : ICurrentUser
{
    public int Id => int.TryParse(accessor.HttpContext?.User.FindFirstValue(ClaimNames.UserId), out var id)
        ? id : throw new InvalidOperationException("No authenticated user.");
}

/// <summary>The login cookie: HttpOnly (script cannot read it), Secure outside development, SameSite=Strict.</summary>
public sealed class SessionCookie(IWebHostEnvironment env)
{
    public const string Name = "session";

    private CookieOptions Options(HttpContext ctx, DateTimeOffset? expires) => new()
    {
        HttpOnly = true,
        Secure = !env.IsDevelopment() || ctx.Request.IsHttps,
        SameSite = SameSiteMode.Strict,
        Path = "/",
        Expires = expires,
    };

    public void Set(HttpContext ctx, AccessToken token) => ctx.Response.Cookies.Append(Name, token.Value, Options(ctx, token.ExpiresAt));
    public void Clear(HttpContext ctx) => ctx.Response.Cookies.Delete(Name, Options(ctx, null));
}

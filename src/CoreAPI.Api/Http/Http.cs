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

/// <summary>
/// The login cookie: HttpOnly (script cannot read it), Secure outside development, SameSite=Strict.
/// Browsers drop a Secure cookie on plain http, so a site served without HTTPS cannot stay signed in. Until HTTPS is set up,
/// <c>Session:AllowInsecureCookie=true</c> (env var Session__AllowInsecureCookie) lets the cookie go out without Secure.
/// Testing only: the cookie and the OTP codes then travel unencrypted. Leave it off once the site uses HTTPS.
/// </summary>
public sealed class SessionCookie(IWebHostEnvironment env, IConfiguration config)
{
    public const string Name = "session";

    private CookieOptions Options(HttpContext ctx, DateTimeOffset? expires) => new()
    {
        HttpOnly = true,
        Secure = !config.GetValue<bool>("Session:AllowInsecureCookie") && (!env.IsDevelopment() || ctx.Request.IsHttps),
        SameSite = SameSiteMode.Strict,
        Path = "/",
        Expires = expires,
    };

    public void Set(HttpContext ctx, AccessToken token) => ctx.Response.Cookies.Append(Name, token.Value, Options(ctx, token.ExpiresAt));
    public void Clear(HttpContext ctx) => ctx.Response.Cookies.Delete(Name, Options(ctx, null));
}

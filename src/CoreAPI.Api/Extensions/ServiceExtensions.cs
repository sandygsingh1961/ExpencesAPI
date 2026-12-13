using System.Text;
using System.Threading.RateLimiting;
using CoreAPI.Api.Http;
using CoreAPI.Application.Options;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace CoreAPI.Api.Extensions;

public static class ServiceExtensions
{
    /// <summary>JWT read from the HttpOnly cookie, fully validated; every endpoint needs login unless marked [AllowAnonymous].</summary>
    public static IServiceCollection AddCookieJwtAuth(this IServiceCollection services)
    {
        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer();
        services.ConfigureOptions<ConfigureJwtBearer>();
        services.AddAuthorizationBuilder().SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());
        return services;
    }

    /// <summary>Brute-force protection per client IP: 10 auth calls and 300 calls overall per minute.</summary>
    public static IServiceCollection AddApiRateLimiting(this IServiceCollection services) => services.AddRateLimiter(o =>
    {
        o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
        o.OnRejected = (ctx, _) =>
        {
            ctx.HttpContext.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("RateLimit")
                .LogWarning("Rate limit hit by {Ip} on {Path}", ctx.HttpContext.Connection.RemoteIpAddress, ctx.HttpContext.Request.Path);
            return ValueTask.CompletedTask;
        };
        static string Ip(HttpContext c) => c.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        static FixedWindowRateLimiterOptions PerMinute(int n) => new() { PermitLimit = n, Window = TimeSpan.FromMinutes(1) };
        o.AddPolicy("auth", c => RateLimitPartition.GetFixedWindowLimiter(Ip(c), _ => PerMinute(10)));
        o.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(c => RateLimitPartition.GetFixedWindowLimiter(Ip(c), _ => PerMinute(300)));
    });

    private sealed class ConfigureJwtBearer(IOptions<JwtOptions> jwt) : IConfigureNamedOptions<JwtBearerOptions>
    {
        public void Configure(JwtBearerOptions o) => Configure(JwtBearerDefaults.AuthenticationScheme, o);

        public void Configure(string? name, JwtBearerOptions o)
        {
            var j = jwt.Value;
            o.MapInboundClaims = false;
            o.TokenValidationParameters = new TokenValidationParameters
            {
                IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(j.Key)), ValidateIssuerSigningKey = true,
                ValidIssuer = j.Issuer, ValidateIssuer = true,
                ValidAudience = j.Audience, ValidateAudience = true,
                ValidateLifetime = true, RequireExpirationTime = true,
                ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
                ClockSkew = TimeSpan.FromSeconds(30),
            };
            o.Events = new JwtBearerEvents
            {
                OnMessageReceived = c => { c.Token = c.Request.Cookies[SessionCookie.Name]; return Task.CompletedTask; },
                OnAuthenticationFailed = c =>
                {
                    c.HttpContext.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("Auth")
                        .LogWarning("Rejected session cookie: {Reason}", c.Exception.GetType().Name);
                    return Task.CompletedTask;
                },
            };
        }
    }
}

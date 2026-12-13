using Microsoft.AspNetCore.Diagnostics;
using Serilog.Context;

namespace CoreAPI.Api.Middleware;

/// <summary>Gives every request an X-Correlation-Id (returned in the response and on every log line).</summary>
public sealed class CorrelationIdMiddleware(RequestDelegate next)
{
    public const string Header = "X-Correlation-Id";

    public async Task Invoke(HttpContext ctx)
    {
        var id = ctx.Request.Headers[Header].FirstOrDefault();
        if (string.IsNullOrWhiteSpace(id) || id.Length > 64 || !id.All(c => char.IsAsciiLetterOrDigit(c) || c == '-'))
            id = Guid.NewGuid().ToString("N");
        ctx.Response.Headers[Header] = id;
        using (LogContext.PushProperty("CorrelationId", id)) await next(ctx);
    }
}

/// <summary>Logs the full exception on the server; the client only gets a generic ProblemDetails (no stack trace).</summary>
public sealed class GlobalExceptionHandler(ILogger<GlobalExceptionHandler> log, IProblemDetailsService problems) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext ctx, Exception ex, CancellationToken ct)
    {
        if (ex is BadHttpRequestException bad) // malformed JSON, body too large ...: the client's mistake, not a server error
        {
            log.LogWarning("Bad request on {Method} {Path}: {Reason}", ctx.Request.Method, ctx.Request.Path, bad.Message);
            ctx.Response.StatusCode = bad.StatusCode;
            return await problems.TryWriteAsync(new ProblemDetailsContext { HttpContext = ctx, ProblemDetails = { Status = bad.StatusCode, Title = "The request could not be read." } });
        }
        log.LogError(ex, "Unhandled exception on {Method} {Path}", ctx.Request.Method, ctx.Request.Path);
        ctx.Response.StatusCode = StatusCodes.Status500InternalServerError;
        return await problems.TryWriteAsync(new ProblemDetailsContext { HttpContext = ctx, ProblemDetails = { Status = 500, Title = "An unexpected error occurred." } });
    }
}

public static class SecurityMiddleware
{
    public static IApplicationBuilder UseSecurityHeaders(this IApplicationBuilder app) => app.Use((ctx, next) =>
    {
        ctx.Response.OnStarting(() =>
        {
            var h = ctx.Response.Headers;
            h["X-Content-Type-Options"] = "nosniff";
            h["X-Frame-Options"] = "DENY";
            h["Referrer-Policy"] = "no-referrer";
            h["Content-Security-Policy"] = "default-src 'none'; frame-ancestors 'none'";
            h["Permissions-Policy"] = "camera=(), microphone=(), geolocation=()";
            h["Cache-Control"] = "no-store"; // responses hold personal data
            return Task.CompletedTask;
        });
        return next();
    });

    /// <summary>CSRF defence in depth (on top of SameSite=Strict): writes must carry a header a cross-site form cannot send.</summary>
    public static IApplicationBuilder UseCsrfHeaderCheck(this IApplicationBuilder app) => app.Use(async (ctx, next) =>
    {
        var m = ctx.Request.Method;
        if (!(HttpMethods.IsGet(m) || HttpMethods.IsHead(m) || HttpMethods.IsOptions(m)) && ctx.Request.Headers["X-Requested-With"] != "XMLHttpRequest")
        {
            ctx.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("Csrf")
                .LogWarning("Blocked {Method} {Path}: missing X-Requested-With header", m, ctx.Request.Path);
            ctx.Response.StatusCode = StatusCodes.Status400BadRequest;
            return;
        }
        await next();
    });
}

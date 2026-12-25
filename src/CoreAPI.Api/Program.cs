using System.Security.Claims;
using CoreAPI.Api.Extensions;
using CoreAPI.Api.Http;
using CoreAPI.Api.Middleware;
using CoreAPI.Application;
using CoreAPI.Application.Abstractions;
using CoreAPI.Infrastructure;
using CoreAPI.Infrastructure.Persistence;
using CoreAPI.Infrastructure.Security;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.EntityFrameworkCore;
using Serilog;

Log.Logger = new LoggerConfiguration().WriteTo.Console().CreateBootstrapLogger();

try
{
    var builder = WebApplication.CreateBuilder(args);

    // Logging: console + daily rolling files (14 days). Every line carries the request's correlation id.
    builder.Host.UseSerilog((ctx, _, cfg) => cfg
        .ReadFrom.Configuration(ctx.Configuration)
        .Enrich.FromLogContext()
        .WriteTo.Console()
        .WriteTo.File("logs/api-.log", rollingInterval: RollingInterval.Day, retainedFileCountLimit: 14,
            outputTemplate: "{Timestamp:yyyy-MM-dd HH:mm:ss.fff zzz} [{Level:u3}] {CorrelationId} {Message:lj}{NewLine}{Exception}"));

    builder.Services
        .AddApplication(builder.Configuration)
        .AddInfrastructure(builder.Configuration)
        .AddCookieJwtAuth()
        .AddApiRateLimiting();

    builder.Services.AddControllers();
    builder.Services.AddHttpContextAccessor();
    builder.Services.AddScoped<ICurrentUser, CurrentUser>();
    builder.Services.AddSingleton<SessionCookie>();
    builder.Services.AddProblemDetails(o => o.CustomizeProblemDetails = c =>
        c.ProblemDetails.Extensions["correlationId"] = c.HttpContext.Response.Headers[CorrelationIdMiddleware.Header].ToString());
    builder.Services.AddExceptionHandler<GlobalExceptionHandler>();
    builder.Services.AddHealthChecks();
    builder.Services.AddOpenApi();
    builder.Services.AddHsts(o => { o.MaxAge = TimeSpan.FromDays(365); o.IncludeSubDomains = true; });
    builder.Services.Configure<ForwardedHeadersOptions>(o =>
    {
        o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
        // Only when the app is reachable solely through a load balancer in a private subnet (security groups enforce that):
        // trust its X-Forwarded-* headers, otherwise HTTPS redirection loops and client IPs are the balancer's.
        if (builder.Configuration.GetValue<bool>("ForwardedHeaders:TrustAll")) { o.KnownIPNetworks.Clear(); o.KnownProxies.Clear(); }
    });
    builder.WebHost.ConfigureKestrel(k => { k.AddServerHeader = false; k.Limits.MaxRequestBodySize = 6_000_000; });

    var app = builder.Build();

    if (app.Configuration.GetValue<bool>("Database:MigrateOnStartup"))
    {
        Directory.CreateDirectory("Data");
        using var scope = app.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.Migrate();
    }

    // The order matters.
    app.UseForwardedHeaders();
    app.UseMiddleware<CorrelationIdMiddleware>();
    app.UseExceptionHandler();
    app.UseSecurityHeaders();
    app.UseSerilogRequestLogging(o =>
    {
        o.GetLevel = (http, _, ex) => ex is not null || http.Response.StatusCode >= 500 ? Serilog.Events.LogEventLevel.Error
            : http.Request.Path.StartsWithSegments("/health") ? Serilog.Events.LogEventLevel.Debug : Serilog.Events.LogEventLevel.Information;
        o.EnrichDiagnosticContext = (d, http) =>
        {
            d.Set("ClientIP", http.Connection.RemoteIpAddress?.ToString());
            d.Set("UserId", http.User.FindFirstValue(ClaimNames.UserId) ?? "anonymous");
        };
    });
    if (!app.Environment.IsDevelopment()) { app.UseHsts(); app.UseHttpsRedirection(); }
    app.UseCsrfHeaderCheck();
    app.UseRateLimiter();
    app.UseAuthentication();
    app.UseAuthorization();

    if (app.Environment.IsDevelopment()) app.MapOpenApi().AllowAnonymous();
    app.MapGet("/", () => Results.Ok(new { name = "Expences API", status = "running", health = "/health", openApi = app.Environment.IsDevelopment() ? "/openapi/v1.json" : null }))
        .AllowAnonymous().ExcludeFromDescription();
    app.MapHealthChecks("/health").AllowAnonymous();
    app.MapControllers();
    app.Run();
}
catch (Exception ex) when (ex is not HostAbortedException)
{
    Log.Fatal(ex, "Application terminated unexpectedly");
}
finally { Log.CloseAndFlush(); }

public partial class Program;

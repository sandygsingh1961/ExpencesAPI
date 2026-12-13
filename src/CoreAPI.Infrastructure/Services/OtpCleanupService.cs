using CoreAPI.Application.Common;
using CoreAPI.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace CoreAPI.Infrastructure.Services;

/// <summary>Deletes old OTP rows hourly so the table does not grow forever.</summary>
public sealed class OtpCleanupService(IServiceScopeFactory scopes, TimeProvider clock, ILogger<OtpCleanupService> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        await Task.Delay(TimeSpan.FromMinutes(1), stop).ConfigureAwait(false); // never race the startup migration
        using var timer = new PeriodicTimer(TimeSpan.FromHours(1));
        do
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                var cutoff = clock.UtcNow().AddDays(-1);
                var n = await db.OtpCodes.Where(c => c.ExpiresAt < cutoff).ExecuteDeleteAsync(stop);
                if (n > 0) log.LogInformation("Removed {Count} old OTP codes", n);
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { log.LogError(ex, "OTP cleanup failed"); }
        } while (await timer.WaitForNextTickAsync(stop).ConfigureAwait(false));
    }
}

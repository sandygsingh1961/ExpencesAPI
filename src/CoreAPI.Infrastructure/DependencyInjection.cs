using CoreAPI.Application.Abstractions;
using CoreAPI.Application.Options;
using CoreAPI.Infrastructure.Persistence;
using CoreAPI.Infrastructure.Security;
using CoreAPI.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace CoreAPI.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration config)
    {
        services.AddDbContext<AppDbContext>(o => o.UseSqlServer(config.GetConnectionString("Default")));
        services.AddScoped<IAppDbContext>(sp => sp.GetRequiredService<AppDbContext>());

        services.AddSingleton<ITokenService, TokenService>();
        services.AddSingleton<ISecretHasher, SecretHasher>();

        // Real email when an SMTP host is configured (Smtp:Host); otherwise the Development-only console sender.
        if (!string.IsNullOrWhiteSpace(config[$"{SmtpOptions.Section}:Host"]))
        {
            services.AddOptions<SmtpOptions>().Bind(config.GetSection(SmtpOptions.Section)).ValidateDataAnnotations()
                .Validate(o => !string.IsNullOrWhiteSpace(o.From), "Smtp:From is required.").ValidateOnStart();
            services.AddSingleton<SmtpOtpSender>();
            services.AddSingleton<BackgroundOtpSender>();                       // answers at once, sends in the background
            services.AddSingleton<IOtpSender>(sp => sp.GetRequiredService<BackgroundOtpSender>());
            services.AddHostedService(sp => sp.GetRequiredService<BackgroundOtpSender>());
        }
        else services.AddSingleton<IOtpSender, ConsoleOtpSender>();

        // Images go to S3 when a bucket is configured (S3:BucketName); otherwise uploads answer 503.
        services.AddOptions<S3Options>().Bind(config.GetSection(S3Options.Section)).ValidateDataAnnotations().ValidateOnStart();
        services.AddSingleton<IFileStorage, S3FileStorage>();

        services.AddHostedService<OtpCleanupService>();
        return services;
    }
}

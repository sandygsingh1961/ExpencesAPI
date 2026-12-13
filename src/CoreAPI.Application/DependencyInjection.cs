using CoreAPI.Application.Features.Auth;
using CoreAPI.Application.Features.Items;
using CoreAPI.Application.Features.Menus;
using CoreAPI.Application.Features.Records;
using CoreAPI.Application.Features.Uploads;
using CoreAPI.Application.Forms;
using CoreAPI.Application.Options;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace CoreAPI.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services, IConfiguration config)
    {
        // Settings are checked at startup: a missing/short Jwt:Key stops the app instead of failing on the first login.
        services.AddOptions<JwtOptions>().Bind(config.GetSection(JwtOptions.Section)).ValidateDataAnnotations().ValidateOnStart();
        services.AddOptions<OtpOptions>().Bind(config.GetSection(OtpOptions.Section)).ValidateDataAnnotations().ValidateOnStart();

        services.AddSingleton<IFormCatalog, FormCatalog>();   // loaded once from catalog.json
        services.AddSingleton<IFormValidator, FormValidator>();
        services.AddSingleton(TimeProvider.System);

        services.AddScoped<IOtpService, OtpService>();
        services.AddScoped<IAuthService, AuthService>();
        services.AddScoped<IRecordService, RecordService>();
        services.AddScoped<IItemService, ItemService>();
        services.AddScoped<IMenuService, MenuService>();
        services.AddScoped<IUploadService, UploadService>();
        return services;
    }
}

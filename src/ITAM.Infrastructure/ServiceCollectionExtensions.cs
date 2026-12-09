using ITAM.Infrastructure.Services;
using Microsoft.Extensions.DependencyInjection;

namespace ITAM.Infrastructure;

public static class ServiceCollectionExtensions
{
    /// <summary>Registers application services (everything except DbContext, Identity and ICurrentUserContext).</summary>
    public static IServiceCollection AddItamServices(this IServiceCollection services, bool registerBackgroundJobs = true)
    {
        services.AddMemoryCache();
        services.AddScoped<ISettingsService, SettingsService>();
        services.AddScoped<IAccessService, AccessService>();
        services.AddScoped<IAuditService, AuditService>();
        services.AddScoped<INotificationService, NotificationService>();
        services.AddScoped<IAssetIdGenerator, AssetIdGenerator>();
        services.AddScoped<IAssetService, AssetService>();
        services.AddScoped<IDashboardService, DashboardService>();
        services.AddScoped<IReportService, ReportService>();
        services.AddScoped<IImportExportService, ImportExportService>();
        services.AddSingleton<IAppEmailSender, SmtpEmailSender>();
        if (registerBackgroundJobs) services.AddHostedService<WarrantyMonitorService>();
        return services;
    }
}

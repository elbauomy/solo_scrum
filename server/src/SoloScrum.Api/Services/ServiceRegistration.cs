namespace SoloScrum.Api.Services;

/// <summary>Every feature's services, registered in one place.</summary>
public static class ServiceRegistration
{
    public static void AddFeatureServices(IServiceCollection services)
    {
        services.AddScoped<AnalyticsService>();
        services.AddScoped<WorkItemService>();
        services.AddScoped<BacklogService>();
        services.AddScoped<TimelineService>();
        services.AddScoped<UtilizationService>();
        services.AddScoped<ReportsService>();
    }
}

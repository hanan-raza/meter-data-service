using MeterDataService.Application.Aggregation;
using MeterDataService.Application.GapFilling;
using MeterDataService.Application.Import;
using MeterDataService.Application.Measurements;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace MeterDataService.Application;

/// <summary>Service registration for the application layer.</summary>
public static class DependencyInjection
{
    /// <summary>
    /// Registers the import pipeline (channel, background service, validation, gap filling, metrics) and the
    /// query services. Repositories come from the infrastructure layer.
    /// </summary>
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.TryAddSingleton(TimeProvider.System);

        // Endpoint and background service must share one queue and one status store.
        services.AddSingleton(_ => new ImportChannel());
        services.AddSingleton<ImportJobTracker>();
        services.AddSingleton(_ => new ValidationEngine());
        services.AddSingleton<GapFillingService>();
        services.AddSingleton<ImportMetrics>();
        services.AddHostedService<ImportBackgroundService>();

        // Scoped like the repositories they read from.
        services.AddScoped<MeasurementQueryService>();
        services.AddScoped<ConsumptionQueryService>();
        return services;
    }
}

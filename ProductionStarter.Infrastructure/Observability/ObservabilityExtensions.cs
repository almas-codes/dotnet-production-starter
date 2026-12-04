using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using Serilog;
using Serilog.Events;

namespace ProductionStarter.Infrastructure.Observability;

public static class ObservabilityExtensions
{
    public const string ServiceName = "ProductionStarter.Api";

    /// <summary>
    /// Serilog for logs, OpenTelemetry for traces and metrics. The OTLP exporter is only added
    /// when <c>OpenTelemetry:OtlpEndpoint</c> is set, so the app runs without a collector.
    /// </summary>
    public static IHostApplicationBuilder AddObservability(this IHostApplicationBuilder builder)
    {
        var logger = new LoggerConfiguration()
            .MinimumLevel.Information()
            .MinimumLevel.Override("Microsoft.AspNetCore", LogEventLevel.Warning)
            .MinimumLevel.Override("Microsoft.EntityFrameworkCore.Database.Command", LogEventLevel.Warning)
            .Enrich.FromLogContext()
            .WriteTo.Console(outputTemplate: "[{Timestamp:HH:mm:ss} {Level:u3}] {Message:lj} {Properties:j}{NewLine}{Exception}")
            .CreateLogger();
        Log.Logger = logger; // Serilog request logging writes through the global logger

        builder.Logging.ClearProviders();
        builder.Services.AddSerilog(logger, dispose: true); // also registers DiagnosticContext for UseSerilogRequestLogging

        var otlpEndpoint = builder.Configuration["OpenTelemetry:OtlpEndpoint"];
        Uri? otlpUri = string.IsNullOrWhiteSpace(otlpEndpoint) ? null : new Uri(otlpEndpoint);

        builder.AddOpenTelemetry()
            .ConfigureResource(resource => resource.AddService(ServiceName))
            .WithTracing(tracing =>
            {
                tracing
                    .AddAspNetCoreInstrumentation()
                    .AddHttpClientInstrumentation()
                    .AddSource("Npgsql"); // DB spans for every EF Core / Dapper command
                if (otlpUri is not null) tracing.AddOtlpExporter(o => o.Endpoint = otlpUri);
            })
            .WithMetrics(metrics =>
            {
                metrics
                    .AddAspNetCoreInstrumentation()
                    .AddHttpClientInstrumentation()
                    .AddRuntimeInstrumentation();
                if (otlpUri is not null) metrics.AddOtlpExporter(o => o.Endpoint = otlpUri);
            });

        return builder;
    }
}

// <copyright file="TelemetryExtensions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Telemetry;

using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Configuration.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using OpenTelemetry;
using OpenTelemetry.Logs;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

/// <summary>
/// Host configuration extensions for OpenTelemetry logging, distributed tracing, and metrics export.
/// </summary>
public static class TelemetryExtensions
{
    private const string OtlpEndpointKey = "OTEL_EXPORTER_OTLP_ENDPOINT";
    private const string HttpInstrumentationName = "System.Net.Http";
    private const string NpgsqlInstrumentationName = "Npgsql";
    private const string RuntimeMeterName = "System.Runtime";
    private const int FlushTimeoutMilliseconds = 5000;

    /// <summary>
    /// Determines whether an OTLP collector endpoint is configured with a non-whitespace value.
    /// </summary>
    /// <param name="configuration">The host configuration store to inspect.</param>
    /// <returns><see langword="true"/> when <c>OTEL_EXPORTER_OTLP_ENDPOINT</c> contains non-whitespace characters; otherwise <see langword="false"/>.</returns>
    public static bool IsOtlpExportConfigured(this IConfiguration configuration)
    {
        return !string.IsNullOrWhiteSpace(configuration[OtlpEndpointKey]);
    }

    /// <summary>
    /// Registers lowest-precedence logging defaults together with OpenTelemetry resource, logging,
    /// distributed tracing, and conditional OTLP export on the application builder.
    /// </summary>
    /// <param name="builder">The web application builder being configured.</param>
    /// <param name="serviceName">The logical OTLP resource <c>service.name</c> value.</param>
    /// <returns>The same <paramref name="builder"/> instance for chaining.</returns>
    public static WebApplicationBuilder AddOpenTelemetry(this WebApplicationBuilder builder, string serviceName)
    {
        ((IHostApplicationBuilder)builder).AddOpenTelemetry(serviceName);
        return builder;
    }

    /// <summary>
    /// Does the same as <see cref="AddOpenTelemetry(WebApplicationBuilder, string)"/> for a host which isn't a web application.
    /// </summary>
    /// <param name="builder">The builder being configured.</param>
    /// <param name="serviceName">The logical OTLP resource <c>service.name</c> value.</param>
    /// <returns>The same <paramref name="builder"/> instance for chaining.</returns>
    public static IHostApplicationBuilder AddOpenTelemetry(this IHostApplicationBuilder builder, string serviceName)
    {
        var fallbackLoggingSource = new MemoryConfigurationSource
        {
            InitialData = new KeyValuePair<string, string?>[]
            {
                new("Logging:LogLevel:Default", "Debug"),
                new("Logging:LogLevel:Microsoft", "Warning"),
                new("Logging:LogLevel:Microsoft.Hosting.Lifetime", "Information"),
                new("Logging:Console:LogLevel:Default", "Information"),
                new("Logging:Console:LogLevel:Microsoft", "Warning"),
                new("Logging:Console:LogLevel:Microsoft.Hosting.Lifetime", "Information"),
            },
        };

        ((IConfigurationBuilder)builder.Configuration).Sources.Insert(0, fallbackLoggingSource);

        var telemetryPipeline = builder.Services
            .AddOpenTelemetry()
            .ConfigureResource(resource => resource.AddService(serviceName))
            .WithLogging(
                configureBuilder: null,
                configureOptions: loggingOptions =>
                {
                    loggingOptions.IncludeScopes = true;
                    loggingOptions.IncludeFormattedMessage = true;
                })
            .WithTracing(tracing => tracing
                .AddAspNetCoreInstrumentation()
                .AddSource(HttpInstrumentationName)
                .AddSource(NpgsqlInstrumentationName));

        if (builder.Configuration.IsOtlpExportConfigured())
        {
            telemetryPipeline.UseOtlpExporter();
        }

        return builder;
    }

    /// <summary>
    /// Subscribes OpenTelemetry metrics to all meters in <paramref name="registry"/> plus ASP.NET Core,
    /// .NET runtime, HTTP client, and PostgreSQL driver meters.
    /// </summary>
    /// <param name="builder">The web application builder being configured.</param>
    /// <param name="registry">The populated application metrics registry.</param>
    /// <returns>The same <paramref name="builder"/> instance for chaining.</returns>
    public static WebApplicationBuilder AddOpenTelemetryMetrics(this WebApplicationBuilder builder, MetricsRegistry registry)
    {
        ((IHostApplicationBuilder)builder).AddOpenTelemetryMetrics(registry);
        return builder;
    }

    /// <summary>
    /// Does the same as <see cref="AddOpenTelemetryMetrics(WebApplicationBuilder, MetricsRegistry)"/> for a host which isn't a web application.
    /// </summary>
    /// <param name="builder">The builder being configured.</param>
    /// <param name="registry">The populated application metrics registry.</param>
    /// <returns>The same <paramref name="builder"/> instance for chaining.</returns>
    public static IHostApplicationBuilder AddOpenTelemetryMetrics(this IHostApplicationBuilder builder, MetricsRegistry registry)
    {
        var subscribedMeters = registry.Meters.ToArray();

        builder.Services
            .AddOpenTelemetry()
            .WithMetrics(metrics => metrics
                .AddMeter(subscribedMeters)
                .AddAspNetCoreInstrumentation()
                .AddMeter(RuntimeMeterName, HttpInstrumentationName, NpgsqlInstrumentationName));

        return builder;
    }

    /// <summary>
    /// Sends what is still waiting in the log. When the services are disposed, it's too late for that.
    /// </summary>
    /// <param name="services">The services of the host.</param>
    /// <remarks>Without telemetry, it does nothing. It doesn't wait longer than five seconds.</remarks>
    public static void FlushLogs(this IServiceProvider services)
    {
        services.GetService<LoggerProvider>()?.ForceFlush(FlushTimeoutMilliseconds);
    }
}

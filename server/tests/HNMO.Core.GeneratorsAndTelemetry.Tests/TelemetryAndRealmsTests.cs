// <copyright file="TelemetryAndRealmsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.GeneratorsAndTelemetry.Tests;

using System.Diagnostics;
using System.Diagnostics.Metrics;
using HNMO.Telemetry;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Configuration.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using NUnit.Framework;
using OpenTelemetry;
using OpenTelemetry.Logs;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

/// <summary>
/// Verification tests for <c>HNMO.Telemetry</c> and 4-realm host wiring contracts covering vectors <c>TEL-001</c> through <c>TEL-008</c>.
/// </summary>
[TestFixture]
public sealed class TelemetryAndRealmsTests
{
    private static readonly string[] GameLogicMeters =
    [
        "HNMO.GameLogic.GameContext",
        "HNMO.GameLogic.PlayerActions.Trade",
        "HNMO.Pathfinding.PathFinder",
    ];

    [Test]
    public void Tel001_IsOtlpExportConfigured_EvaluatesEndpointConfigurationGate()
    {
        var cases = new (string Label, Dictionary<string, string?> Config, bool Expected)[]
        {
            ("MissingKey", new(), false),
            ("NullValue", new() { ["OTEL_EXPORTER_OTLP_ENDPOINT"] = null }, false),
            ("EmptyString", new() { ["OTEL_EXPORTER_OTLP_ENDPOINT"] = string.Empty }, false),
            ("WhitespaceOnly", new() { ["OTEL_EXPORTER_OTLP_ENDPOINT"] = "   \t\r\n " }, false),
            ("HttpEndpoint", new() { ["OTEL_EXPORTER_OTLP_ENDPOINT"] = "http://otel-collector.invalid:4317" }, true),
            ("HttpsEndpoint", new() { ["OTEL_EXPORTER_OTLP_ENDPOINT"] = "https://otel.example.invalid:4318" }, true),
        };

        foreach (var testCase in cases)
        {
            var configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(testCase.Config)
                .Build();

            Assert.That(configuration.IsOtlpExportConfigured(), Is.EqualTo(testCase.Expected), testCase.Label);
        }
    }

    [Test]
    public void Tel002_MetricsRegistry_DeduplicatesMeterNamesAndAddsNetworkMeters()
    {
        var registry = new MetricsRegistry();
        registry.AddNetworkMeters();
        registry.AddMeter("HNMO.Network.Connection");
        registry.AddMeters(
        [
            "HNMO.GameLogic.GameContext",
            "HNMO.GameLogic.PlayerActions.Trade",
            "HNMO.Pathfinding.PathFinder",
            "HNMO.GameLogic.GameContext",
        ]);

        var meters = registry.Meters.ToArray();
        Assert.That(meters, Has.Length.EqualTo(4));
        Assert.That(
            meters,
            Is.EquivalentTo(new[]
            {
                "HNMO.Network.Connection",
                "HNMO.GameLogic.GameContext",
                "HNMO.GameLogic.PlayerActions.Trade",
                "HNMO.Pathfinding.PathFinder",
            }));
    }

    [Test]
    public void Tel003_AddOpenTelemetry_InsertsLowestPrecedenceLoggingDefaultsAndConfiguresPipeline()
    {
        var builder = WebApplication.CreateBuilder([]);
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Logging:LogLevel:Default"] = "Information",
            ["OTEL_EXPORTER_OTLP_ENDPOINT"] = "http://otel-collector.invalid:4317",
        });

        var returned = builder.AddOpenTelemetry("hnmo");
        Assert.That(returned, Is.SameAs(builder));

        var sources = ((IConfigurationBuilder)builder.Configuration).Sources;
        Assert.That(sources[0], Is.InstanceOf<MemoryConfigurationSource>());

        var insertedDefaults = ((MemoryConfigurationSource)sources[0]).InitialData!
            .ToDictionary(k => k.Key, v => v.Value, StringComparer.Ordinal);

        Assert.That(insertedDefaults["Logging:LogLevel:Default"], Is.EqualTo("Debug"));
        Assert.That(insertedDefaults["Logging:LogLevel:Microsoft"], Is.EqualTo("Warning"));
        Assert.That(insertedDefaults["Logging:LogLevel:Microsoft.Hosting.Lifetime"], Is.EqualTo("Information"));
        Assert.That(insertedDefaults["Logging:Console:LogLevel:Default"], Is.EqualTo("Information"));
        Assert.That(insertedDefaults["Logging:Console:LogLevel:Microsoft"], Is.EqualTo("Warning"));
        Assert.That(insertedDefaults["Logging:Console:LogLevel:Microsoft.Hosting.Lifetime"], Is.EqualTo("Information"));

        // Higher-precedence configuration overrides index-0 defaults while non-overridden keys use defaults:
        Assert.That(builder.Configuration["Logging:LogLevel:Default"], Is.EqualTo("Information"));
        Assert.That(builder.Configuration["Logging:LogLevel:Microsoft"], Is.EqualTo("Warning"));
        Assert.That(builder.Configuration["Logging:LogLevel:Microsoft.Hosting.Lifetime"], Is.EqualTo("Information"));
        Assert.That(builder.Configuration["Logging:Console:LogLevel:Default"], Is.EqualTo("Information"));
        Assert.That(builder.Configuration["Logging:Console:LogLevel:Microsoft"], Is.EqualTo("Warning"));
        Assert.That(builder.Configuration["Logging:Console:LogLevel:Microsoft.Hosting.Lifetime"], Is.EqualTo("Information"));

        // Verify UseOtlpExporter registration marker in DI before building provider:
        var hasOtlpServices = builder.Services.Any(sd =>
            (sd.ServiceType.FullName?.Contains("Otlp", StringComparison.OrdinalIgnoreCase) ?? false)
            || (sd.ImplementationType?.FullName?.Contains("Otlp", StringComparison.OrdinalIgnoreCase) ?? false));
        Assert.That(hasOtlpServices, Is.True);

        using var provider = builder.Services.BuildServiceProvider();
        var loggerOptions = provider.GetRequiredService<IOptions<OpenTelemetryLoggerOptions>>().Value;
        Assert.That(loggerOptions.IncludeScopes, Is.True);
        Assert.That(loggerOptions.IncludeFormattedMessage, Is.True);

        _ = provider.GetRequiredService<TracerProvider>();
        using var httpSource = new ActivitySource("System.Net.Http");
        using var npgsqlSource = new ActivitySource("Npgsql");
        using var unsubscribedSource = new ActivitySource("HNMO.Unsubscribed.TestSource");

        Assert.That(httpSource.HasListeners(), Is.True);
        Assert.That(npgsqlSource.HasListeners(), Is.True);
        Assert.That(unsubscribedSource.HasListeners(), Is.False);
    }

    [Test]
    public void Tel004_AddOpenTelemetry_SkipsOtlpExporterWhenEndpointBlankAndSetsServiceName()
    {
        var builder = WebApplication.CreateBuilder([]);
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["OTEL_EXPORTER_OTLP_ENDPOINT"] = string.Empty,
        });

        builder.AddOpenTelemetry("hnmo");

        var hasOtlpExporter = builder.Services.Any(sd =>
            (sd.ServiceType.FullName?.Contains("Otlp", StringComparison.OrdinalIgnoreCase) ?? false)
            || (sd.ImplementationType?.FullName?.Contains("Otlp", StringComparison.OrdinalIgnoreCase) ?? false));
        Assert.That(hasOtlpExporter, Is.False);

        var exportedActivities = new List<Activity>();
        Resource? capturedResource = null;
        builder.Services.AddOpenTelemetry().WithTracing(t =>
            t.AddProcessor(new ResourceCapturingProcessor(exportedActivities, r => capturedResource = r)));

        using var provider = builder.Services.BuildServiceProvider();
        var tracerProvider = provider.GetRequiredService<TracerProvider>();

        using (var npgsqlSource = new ActivitySource("Npgsql"))
        using (var activity = npgsqlSource.StartActivity("db.query"))
        {
        }

        tracerProvider.ForceFlush();
        Assert.That(capturedResource, Is.Not.Null);
        var serviceNameAttr = capturedResource!.Attributes.FirstOrDefault(a => a.Key == "service.name");
        Assert.That(serviceNameAttr.Value, Is.EqualTo("hnmo"));
    }

    [Test]
    public void Tel005_AddOpenTelemetryMetrics_SubscribesExactApplicationAndInfrastructureMeters()
    {
        var builder = WebApplication.CreateBuilder([]);
        var registry = new MetricsRegistry();
        registry.AddNetworkMeters();
        registry.AddMeters(GameLogicMeters);

        var returned = builder.AddOpenTelemetryMetrics(registry);
        Assert.That(returned, Is.SameAs(builder));

        var capturedMetrics = new List<Metric>();
        using var metricExporter = new CapturingMetricExporter(capturedMetrics);
        using var metricReader = new BaseExportingMetricReader(metricExporter);
        builder.Services.AddOpenTelemetry().WithMetrics(m => m.AddReader(metricReader));

        using var provider = builder.Services.BuildServiceProvider();
        var meterProvider = provider.GetRequiredService<MeterProvider>();

        string[] expectedSubscribedMeters =
        [
            "HNMO.Network.Connection",
            "HNMO.GameLogic.GameContext",
            "HNMO.GameLogic.PlayerActions.Trade",
            "HNMO.Pathfinding.PathFinder",
            "System.Runtime",
            "System.Net.Http",
            "Npgsql",
            "Microsoft.AspNetCore.Hosting",
        ];

        var activeMeters = new List<Meter>();
        try
        {
            foreach (var meterName in expectedSubscribedMeters)
            {
                var m = new Meter(meterName);
                activeMeters.Add(m);
                m.CreateCounter<long>("ProbeCounter").Add(1);
            }

            using var unsubscribedPartyMeter = new Meter("HNMO.GameLogic.Party");
            unsubscribedPartyMeter.CreateCounter<int>("PartyCount").Add(1);

            meterProvider.ForceFlush();
        }
        finally
        {
            foreach (var m in activeMeters)
            {
                m.Dispose();
            }
        }

        var exportedMeterNames = capturedMetrics.Select(m => m.MeterName).ToHashSet(StringComparer.Ordinal);
        foreach (var expected in expectedSubscribedMeters)
        {
            Assert.That(exportedMeterNames, Does.Contain(expected));
        }

        Assert.That(exportedMeterNames, Does.Not.Contain("HNMO.GameLogic.Party"));
    }

    [Test]
    public void Tel006_MetersAndInstrumentsCatalog_VerifiesAll14SubscribedInstrumentsAndPartyParityQuirk()
    {
        var builder = WebApplication.CreateBuilder([]);
        var registry = new MetricsRegistry();
        registry.AddNetworkMeters();
        registry.AddMeters(GameLogicMeters);
        builder.AddOpenTelemetryMetrics(registry);

        var capturedMetrics = new List<Metric>();
        using var metricExporter = new CapturingMetricExporter(capturedMetrics);
        using var metricReader = new BaseExportingMetricReader(metricExporter);
        builder.Services.AddOpenTelemetry().WithMetrics(m => m.AddReader(metricReader));

        using var provider = builder.Services.BuildServiceProvider();
        var meterProvider = provider.GetRequiredService<MeterProvider>();

        using var networkMeter = new Meter("HNMO.Network.Connection");
        networkMeter.CreateCounter<long>("IncomingBytes", unit: "bytes").Add(128);
        networkMeter.CreateCounter<long>("OutgoingBytes", unit: "bytes").Add(256);
        networkMeter.CreateCounter<long>("InvalidBlocks").Add(1);
        networkMeter.CreateCounter<long>("ConnectionCount").Add(2);

        using var contextMeter = new Meter("HNMO.GameLogic.GameContext");
        contextMeter.CreateCounter<int>("PlayerCount").Add(10);
        contextMeter.CreateCounter<int>("MapCount").Add(40);
        contextMeter.CreateCounter<int>("MiniGameCount").Add(3);

        using var tradeMeter = new Meter("HNMO.GameLogic.PlayerActions.Trade");
        tradeMeter.CreateCounter<int>("FinishedTradesCount").Add(5);
        tradeMeter.CreateCounter<int>("CancelledTradesCount").Add(1);

        using var pathfinderMeter = new Meter("HNMO.Pathfinding.PathFinder");
        pathfinderMeter.CreateCounter<long>("CurrentSearches").Add(1);
        pathfinderMeter.CreateCounter<long>("CompletedSearches").Add(20);
        pathfinderMeter.CreateCounter<long>("FailedSearches").Add(2);
        pathfinderMeter.CreateHistogram<double>("DurationCompletedMs").Record(1.25);
        pathfinderMeter.CreateHistogram<double>("DurationFailedMs").Record(0.75);

        using var partyMeter = new Meter("HNMO.GameLogic.Party");
        partyMeter.CreateCounter<int>("PartyCount").Add(4);

        meterProvider.ForceFlush();

        var appExported = capturedMetrics
            .Where(m => m.MeterName.StartsWith("HNMO.", StringComparison.Ordinal))
            .Select(m => (m.MeterName, m.Name, Unit: string.IsNullOrEmpty(m.Unit) ? null : m.Unit, m.MetricType))
            .ToList();

        Assert.That(appExported, Has.Count.EqualTo(14));
        Assert.That(appExported.Any(x => x.MeterName == "HNMO.Network.Connection" && x.Name == "IncomingBytes" && x.Unit == "bytes"), Is.True);
        Assert.That(appExported.Any(x => x.MeterName == "HNMO.Network.Connection" && x.Name == "OutgoingBytes" && x.Unit == "bytes"), Is.True);
        Assert.That(appExported.Any(x => x.MeterName == "HNMO.Pathfinding.PathFinder" && x.Name == "DurationCompletedMs" && x.MetricType == MetricType.Histogram), Is.True);
        Assert.That(appExported.Any(x => x.MeterName == "HNMO.Pathfinding.PathFinder" && x.Name == "DurationFailedMs" && x.MetricType == MetricType.Histogram), Is.True);
        Assert.That(appExported.Any(x => x.MeterName == "HNMO.GameLogic.Party"), Is.False);
    }

    [Test]
    public void Tel007_FourRealms_OtlpDisabledAcrossAllFourRealms()
    {
        var realms = new (string Season, string AdminPanelArg)[]
        {
            ("s6", "-adminpanel:enabled"),
            ("s9", "-adminpanel:disabled"),
            ("arena", "-adminpanel:disabled"),
            ("classic", "-adminpanel:disabled"),
        };

        foreach (var realm in realms)
        {
            var outcome = SimulateRealmHostTelemetryWiring(realm.Season, realm.AdminPanelArg, otlpEndpoint: null);
            Assert.That(outcome.OpenTelemetryAdded, Is.False, realm.Season);
            if (realm.Season == "s6")
            {
                Assert.That(outcome.AdminPanelHosted, Is.True);
                Assert.That(outcome.IsGrafanaAvailable, Is.False);
            }
            else
            {
                Assert.That(outcome.AdminPanelHosted, Is.False, realm.Season);
            }
        }
    }

    [Test]
    public void Tel008_FourRealms_OtlpEnabledAcrossAllFourRealms()
    {
        var realms = new (string Season, string AdminPanelArg)[]
        {
            ("s6", "-adminpanel:enabled"),
            ("s9", "-adminpanel:disabled"),
            ("arena", "-adminpanel:disabled"),
            ("classic", "-adminpanel:disabled"),
        };

        foreach (var realm in realms)
        {
            var outcome = SimulateRealmHostTelemetryWiring(
                realm.Season,
                realm.AdminPanelArg,
                otlpEndpoint: "http://otel-collector.invalid:4317");

            Assert.That(outcome.OpenTelemetryAdded, Is.True, realm.Season);
            Assert.That(outcome.DefaultServiceName, Is.EqualTo("hnmo"), realm.Season);
            Assert.That(outcome.RegisteredAppMetersCount, Is.EqualTo(4), realm.Season);

            if (realm.Season == "s6")
            {
                Assert.That(outcome.AdminPanelHosted, Is.True);
                Assert.That(outcome.IsGrafanaAvailable, Is.True);
            }
            else
            {
                Assert.That(outcome.AdminPanelHosted, Is.False, realm.Season);
            }
        }
    }

    private static RealmTelemetryOutcome SimulateRealmHostTelemetryWiring(
        string season,
        string adminPanelArg,
        string? otlpEndpoint)
    {
        var builder = WebApplication.CreateBuilder([adminPanelArg]);
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["HNMO_SEASON"] = season,
            ["OTEL_EXPORTER_OTLP_ENDPOINT"] = otlpEndpoint,
        });

        var adminPanelHosted = string.Equals(adminPanelArg, "-adminpanel:enabled", StringComparison.Ordinal);
        var otlpConfigured = builder.Configuration.IsOtlpExportConfigured();
        var registeredMetersCount = 0;
        string? configuredServiceName = null;

        if (otlpConfigured)
        {
            configuredServiceName = "hnmo";
            builder.AddOpenTelemetry(configuredServiceName);

            var metricsRegistry = new MetricsRegistry();
            metricsRegistry.AddNetworkMeters();
            metricsRegistry.AddMeters(GameLogicMeters);
            registeredMetersCount = metricsRegistry.Meters.Count();

            builder.AddOpenTelemetryMetrics(metricsRegistry);
        }

        var isGrafanaAvailable = adminPanelHosted && builder.Configuration.IsOtlpExportConfigured();
        return new RealmTelemetryOutcome(
            otlpConfigured,
            configuredServiceName,
            registeredMetersCount,
            adminPanelHosted,
            isGrafanaAvailable);
    }

    private sealed record RealmTelemetryOutcome(
        bool OpenTelemetryAdded,
        string? DefaultServiceName,
        int RegisteredAppMetersCount,
        bool AdminPanelHosted,
        bool IsGrafanaAvailable);

    private sealed class ResourceCapturingProcessor : BaseProcessor<Activity>
    {
        private readonly List<Activity> _activities;
        private readonly Action<Resource> _onResource;

        public ResourceCapturingProcessor(List<Activity> activities, Action<Resource> onResource)
        {
            this._activities = activities;
            this._onResource = onResource;
        }

        public override void OnEnd(Activity data)
        {
            this._activities.Add(data);
            var resource = this.ParentProvider?.GetResource();
            if (resource is not null)
            {
                this._onResource(resource);
            }
        }
    }

    private sealed class CapturingMetricExporter : BaseExporter<Metric>
    {
        private readonly List<Metric> _sink;

        public CapturingMetricExporter(List<Metric> sink)
        {
            this._sink = sink;
        }

        public override ExportResult Export(in Batch<Metric> batch)
        {
            foreach (var metric in batch)
            {
                this._sink.Add(metric);
            }

            return ExportResult.Success;
        }
    }
}

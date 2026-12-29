// <copyright file="TelemetryEdgeCaseParityTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.GeneratorsAndTelemetry.Tests;

using System.Diagnostics;
using System.Diagnostics.Metrics;
using HNMO.PlugIns.Generators;
using HNMO.Telemetry;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Configuration.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using NUnit.Framework;
using OpenTelemetry;
using OpenTelemetry.Logs;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

/// <summary>Additional deterministic offline edge-case parity tests for <c>HNMO.Telemetry</c> and <c>HNMO.PlugIns.Generators</c>.</summary>
[TestFixture]
public sealed class TelemetryEdgeCaseParityTests
{
    [Test]
    public void MetricsRegistryPreservesOrdinalCaseAndRepeatedNetworkCallsAreIdempotent()
    {
        var registry = new MetricsRegistry();
        registry.AddNetworkMeters();
        registry.AddNetworkMeters();
        registry.AddMeters([]);
        registry.AddMeter("HNMO.Custom.Meter");
        registry.AddMeter("hnmo.custom.meter");
        registry.AddMeter("HNMO.Custom.Meter");

        Assert.That(
            registry.Meters,
            Is.EquivalentTo(new[]
            {
                "HNMO.Network.Connection",
                "HNMO.Custom.Meter",
                "hnmo.custom.meter",
            }));
    }

    [Test]
    public void HostApplicationBuilderOverloadsConfigureTracingMetricsAndServiceName()
    {
        var builder = Host.CreateApplicationBuilder();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Logging:LogLevel:Default"] = "Error",
            ["OTEL_EXPORTER_OTLP_ENDPOINT"] = "   ",
        });

        var returned = builder.AddOpenTelemetry("hnmo-worker");
        Assert.That(returned, Is.SameAs(builder));

        var sources = ((IConfigurationBuilder)builder.Configuration).Sources;
        Assert.Multiple(() =>
        {
            Assert.That(sources[0], Is.InstanceOf<MemoryConfigurationSource>());
            Assert.That(builder.Configuration["Logging:LogLevel:Default"], Is.EqualTo("Error"));
        });

        var registry = new MetricsRegistry();
        registry.AddMeter("HNMO.Worker.TestMeter");
        Assert.That(builder.AddOpenTelemetryMetrics(registry), Is.SameAs(builder));

        Resource? capturedResource = null;
        var capturedMetrics = new List<Metric>();
        using var exporter = new CapturingMetricExporter(capturedMetrics);
        using var reader = new BaseExportingMetricReader(exporter);
        builder.Services.AddOpenTelemetry()
            .WithTracing(t => t.AddProcessor(new ResourceCapturingProcessor(r => capturedResource = r)))
            .WithMetrics(m => m.AddReader(reader));

        using var provider = builder.Services.BuildServiceProvider();
        var tracer = provider.GetRequiredService<TracerProvider>();
        using (var source = new ActivitySource("Npgsql"))
        using (source.StartActivity("ping"))
        {
        }

        tracer.ForceFlush();
        Assert.That(capturedResource?.Attributes.FirstOrDefault(a => a.Key == "service.name").Value, Is.EqualTo("hnmo-worker"));

        var meterProvider = provider.GetRequiredService<MeterProvider>();
        using (var workerMeter = new Meter("HNMO.Worker.TestMeter"))
        {
            workerMeter.CreateCounter<long>("Jobs").Add(3);
        }

        meterProvider.ForceFlush();
        Assert.That(capturedMetrics.Select(m => m.MeterName), Does.Contain("HNMO.Worker.TestMeter"));
        Assert.DoesNotThrow(() => provider.FlushLogs());
    }

    [Test]
    public void FlushLogsIsSafeNoOpWithoutTelemetryProvider()
    {
        using var bareProvider = new ServiceCollection().BuildServiceProvider();
        Assert.That(bareProvider.GetService<LoggerProvider>(), Is.Null);
        Assert.DoesNotThrow(() => bareProvider.FlushLogs());
    }

    [Test]
    public void PlugInProxyGeneratorEmitsEmptyProxyForZeroMethodInterfaceWithoutDiagnostics()
    {
        const string attrSource = """
            namespace HNMO.PlugIns;
            using System;

            [AttributeUsage(AttributeTargets.Interface)]
            public sealed class PlugInPointAttribute : Attribute
            {
                public PlugInPointAttribute(string name, string description)
                {
                }
            }
            """;

        const string sampleSource = """
            namespace HNMO.Sample;
            using HNMO.PlugIns;

            [PlugInPoint("Empty", "No methods")]
            public interface IEmptyPoint
            {
            }
            """;

        var compilation = RoslynCompilationHarness.CreateCompilation("HNMO.EmptyPoint", [attrSource, sampleSource]);
        var (runResult, _, diagnostics) = RoslynCompilationHarness.RunGenerators(compilation, new PlugInProxyGenerator());

        Assert.Multiple(() =>
        {
            Assert.That(diagnostics, Is.Empty);
            Assert.That(runResult.Results[0].GeneratedSources, Has.Length.EqualTo(1));
            var generated = runResult.Results[0].GeneratedSources[0];
            Assert.That(generated.HintName, Is.EqualTo("HNMO.Sample.IEmptyPoint.Proxy.g.cs"));
            Assert.That(generated.SourceText.ToString(), Does.Contain("internal sealed class EmptyPointProxy"));
            Assert.That(generated.SourceText.ToString(), Does.Contain("PlugInProxyRegistry.Register<global::HNMO.Sample.IEmptyPoint>"));
        });
    }

    private sealed class ResourceCapturingProcessor(Action<Resource> onResource) : BaseProcessor<Activity>
    {
        public override void OnEnd(Activity data)
        {
            if (this.ParentProvider?.GetResource() is { } resource)
            {
                onResource(resource);
            }
        }
    }

    private sealed class CapturingMetricExporter(List<Metric> sink) : BaseExporter<Metric>
    {
        public override ExportResult Export(in Batch<Metric> batch)
        {
            foreach (var metric in batch)
            {
                sink.Add(metric);
            }

            return ExportResult.Success;
        }
    }
}

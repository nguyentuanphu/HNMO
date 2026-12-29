// <copyright file="PlugInEdgeCaseParityTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.PlugIns.Tests
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Runtime.InteropServices;
    using System.Text.Json;

    /// <summary>Additional deterministic offline edge-case parity tests for <see cref="PlugInManager"/>, strategies, and configuration helpers.</summary>
    [TestFixture]
    public sealed class PlugInEdgeCaseParityTests
    {
        [PlugInPoint("Parity Event", "Parity event test point.")]
        [Guid("60000000-0000-0000-0000-000000000001")]
        public interface IParityEvent
        {
            void Fire(List<string> log);
        }

        [PlugInPoint("Parity Strategy", "Parity strategy test point.")]
        [Guid("60000000-0000-0000-0000-000000000002")]
        public interface IParityStrategy : IStrategyPlugIn<string>
        {
        }

        public interface IPlainUnmarkedInterface
        {
            void Run();
        }

        [Test]
        public void UnknownPlugInOperationsAreSafeNoOpsAndDoNotEmitDuplicateLifecycleEvents()
        {
            var manager = CreateManager(out _);
            var activated = 0;
            var deactivated = 0;
            var configured = 0;
            manager.PlugInActivated += (_, _) => activated++;
            manager.PlugInDeactivated += (_, _) => deactivated++;
            manager.PlugInConfigurationChanged += (_, _) => configured++;

            var unknownId = Guid.Parse("69999999-9999-9999-9999-999999999999");
            manager.ActivatePlugIn(unknownId);
            manager.DeactivatePlugIn(unknownId);
            manager.ConfigurePlugIn(unknownId, new PlugInConfiguration { TypeId = unknownId });
            manager.ConfigurePlugIn(typeof(PlainPlugIn), new PlugInConfiguration { TypeId = typeof(PlainPlugIn).GUID });
            Assert.Multiple(() =>
            {
                Assert.That(manager.IsPlugInActive(unknownId), Is.False);
                Assert.That(manager.GetActivePlugInsOf<IParityEvent>(), Is.Empty);
                Assert.That(manager.GetKnownPlugInsOf<IPlainUnmarkedInterface>(), Is.Empty);
                Assert.That((activated, deactivated, configured), Is.EqualTo((0, 0, 0)));
            });

            var instance = new ParityPlugInA();
            manager.RegisterPlugInAtPlugInPoint<IParityEvent>(instance);
            Assert.That(activated, Is.EqualTo(0));

            manager.ActivatePlugIn<ParityPlugInA>();
            manager.ActivatePlugIn<ParityPlugInA>();
            Assert.That(activated, Is.EqualTo(0));

            manager.DeactivatePlugIn<ParityPlugInA>();
            manager.DeactivatePlugIn<ParityPlugInA>();
            Assert.That(deactivated, Is.EqualTo(1));

            manager.ActivatePlugIn<ParityPlugInA>();
            manager.ActivatePlugIn<ParityPlugInA>();
            Assert.That(activated, Is.EqualTo(1));
        }

        [Test]
        public void ReadConfigurationsIsolatesFaultyRowSubscriberAndContinuesApplyingRemainingRows()
        {
            var manager = CreateManager(out var loggerFactory);
            manager.RegisterPlugInAtPlugInPoint<IParityEvent>(new ParityPlugInA());
            manager.RegisterPlugInAtPlugInPoint<IParityEvent>(new ParityPlugInB());
            manager.DeactivatePlugIn<ParityPlugInA>();
            manager.DeactivatePlugIn<ParityPlugInB>();

            manager.PlugInActivated += (_, e) =>
            {
                if (e.PlugInType == typeof(ParityPlugInA))
                {
                    throw new InvalidOperationException("Subscriber failure on A");
                }
            };

            var rows = new[]
            {
                new PlugInConfiguration { TypeId = typeof(ParityPlugInA).GUID, IsActive = true },
                new PlugInConfiguration { TypeId = typeof(ParityPlugInB).GUID, IsActive = true },
            };

            Assert.DoesNotThrow(() => manager.ReadConfigurations(rows));
            Assert.Multiple(() =>
            {
                Assert.That(manager.IsPlugInActive(typeof(ParityPlugInA)), Is.True);
                Assert.That(manager.IsPlugInActive(typeof(ParityPlugInB)), Is.True);
                Assert.That(loggerFactory.Provider.HasErrorContaining("failed during application"), Is.True);
            });
        }

        [Test]
        public void RegisterPlugInOnUnmarkedInterfaceLogsWarningAndSkips()
        {
            var manager = CreateManager(out var loggerFactory);
            manager.RegisterPlugIn<IPlainUnmarkedInterface, PlainPlugIn>();

            Assert.Multiple(() =>
            {
                Assert.That(loggerFactory.Provider.HasWarningContaining("Skipping"), Is.True);
                Assert.That(manager.GetKnownPlugInsOf<IPlainUnmarkedInterface>(), Is.Empty);
            });
        }

        [Test]
        public void NotifyObservedConfigurationRefreshRespectsStateAndLatestRow()
        {
            var manager = CreateManager(out _);
            manager.RegisterPlugInAtPlugInPoint<IParityEvent>(new ParityPlugInA());

            var events = new List<string>();
            manager.PlugInActivated += (_, _) => events.Add("activated");
            manager.PlugInConfigurationChanged += (_, e) => events.Add($"cfg:{e.Configuration.CustomConfiguration}");

            // Active without observed row -> raises PlugInActivated.
            manager.NotifyObservedConfigurationRefresh(typeof(ParityPlugInA));
            Assert.That(events, Is.EqualTo(new[] { "activated" }));

            // Inactive -> emits nothing.
            events.Clear();
            manager.DeactivatePlugIn<ParityPlugInA>();
            manager.NotifyObservedConfigurationRefresh(typeof(ParityPlugInA));
            Assert.That(events, Is.Empty);

            // Active with observed row -> emits PlugInConfigurationChanged with latest row.
            var row = new PlugInConfiguration { TypeId = typeof(ParityPlugInA).GUID, IsActive = true, CustomConfiguration = "{\"v\":2}" };
            manager.ReadConfigurations([row]);
            events.Clear();
            manager.NotifyObservedConfigurationRefresh(typeof(ParityPlugInA));
            Assert.That(events, Is.EqualTo(new[] { "cfg:{\"v\":2}" }));
        }

        [Test]
        public void StrategyProviderSnapshotsAndManualReactivationOrderingWorkDeterministically()
        {
            var manager = CreateManager(out var loggerFactory);
            var first = new StrategyAlpha();
            var second = new StrategyBeta();

            manager.RegisterPlugInAtPlugInPoint<IParityStrategy>(first);
            manager.RegisterPlugInAtPlugInPoint<IParityStrategy>(second);

            var provider = manager.GetStrategyProvider<string, IParityStrategy>()!;
            var initialSnapshot = provider.AvailableStrategies.ToList();
            Assert.Multiple(() =>
            {
                Assert.That(provider["shared"], Is.SameAs(first));
                Assert.That(initialSnapshot, Is.EqualTo(new IParityStrategy[] { first }));
                Assert.That(loggerFactory.Provider.HasWarningContaining("shared"), Is.True);
            });

            // Deactivating first does not promote already-active second automatically; snapshot stays immutable.
            manager.DeactivatePlugIn<StrategyAlpha>();
            Assert.Multiple(() =>
            {
                Assert.That(provider["shared"], Is.Null);
                Assert.That(provider.AvailableStrategies, Is.Empty);
                Assert.That(initialSnapshot, Is.EqualTo(new IParityStrategy[] { first }));
            });

            // Explicitly cycling second binds it as the new winner.
            manager.DeactivatePlugIn<StrategyBeta>();
            manager.ActivatePlugIn<StrategyBeta>();
            Assert.That(provider["shared"], Is.SameAs(second));
        }

        [Test]
        public void PlugInConfigurationExtensionsHandleNullSetAndMalformedJson()
        {
            var config = new PlugInConfiguration { CustomConfiguration = "{\"Label\":\"initial\"}" };
            config.SetConfiguration<SamplePayload>(null);
            Assert.That(config.CustomConfiguration, Is.Null);
            Assert.That(config.GetConfiguration<SamplePayload>(), Is.Null);

            config.CustomConfiguration = "{not-json";
            Assert.Throws<JsonException>(() => config.GetConfiguration<SamplePayload>());

            Assert.Throws<ArgumentNullException>(() => ((PlugInConfiguration)null!).GetConfiguration<SamplePayload>());
            Assert.Throws<ArgumentNullException>(() => ((PlugInConfiguration)null!).SetConfiguration(new SamplePayload()));
        }

        private static PlugInManager CreateManager(out RecordingLoggerFactory loggerFactory)
        {
            loggerFactory = new RecordingLoggerFactory();
            return new PlugInManager(null, loggerFactory, EmptyServiceProvider.Instance, null);
        }

        private sealed class SamplePayload
        {
            public string? Label { get; set; }
        }

        [Guid("61000000-0000-0000-0000-000000000001")]
        private sealed class ParityPlugInA : IParityEvent
        {
            public void Fire(List<string> log) => log.Add("A");
        }

        [Guid("61000000-0000-0000-0000-000000000002")]
        private sealed class ParityPlugInB : IParityEvent
        {
            public void Fire(List<string> log) => log.Add("B");
        }

        [Guid("61000000-0000-0000-0000-000000000003")]
        private sealed class PlainPlugIn : IPlainUnmarkedInterface
        {
            public void Run()
            {
            }
        }

        [Guid("61000000-0000-0000-0000-000000000011")]
        private sealed class StrategyAlpha : IParityStrategy
        {
            public string Key => "shared";
        }

        [Guid("61000000-0000-0000-0000-000000000012")]
        private sealed class StrategyBeta : IParityStrategy
        {
            public string Key => "shared";
        }
    }
}

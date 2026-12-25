// <copyright file="ActivationConfigAndLoadingTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.PlugIns.Tests
{
    using System;
    using System.Collections.Generic;
    using System.ComponentModel.DataAnnotations;
    using System.IO;
    using System.Linq;
    using System.Reflection;
    using System.Reflection.Emit;
    using System.Runtime.CompilerServices;
    using System.Runtime.InteropServices;
    using System.Text.Json;
    using System.Text.Json.Serialization;
    using System.Threading;
    using System.Threading.Tasks;

    [TestFixture]
    [NonParallelizable]
    public class ActivationConfigAndLoadingTests
    {
        [PlugInPoint("Config Point", "Config test point.")]
        [Guid("40000000-0000-0000-0000-000000000001")]
        public interface IConfigPoint
        {
            void Ping();
        }

        [Test]
        public void DC001_ShouldScanAssembly_SkipsFrameworkPrefixes()
        {
            var cases = new[]
            {
                ("System.Runtime, Version=10.0.0.0", false),
                ("Microsoft.Extensions.Logging, Version=10.0.0.0", false),
                ("Nito.AsyncEx.Coordination, Version=5.1.2.0", false),
                ("Blazor.Sample, Version=1.0.0.0", false),
                ("HNMO.GameLogic, Version=1.0.0.0", true),
            };

            foreach (var (fullName, expected) in cases)
            {
                Assert.That(PlugInRegistryStore.ShouldScanAssembly(new FakeNamedAssembly(fullName)), Is.EqualTo(expected), fullName);
            }
        }

        [Test]
        public void DC002_DisableGeneratedRegistriesSwitch_MatchesContractAndForcesReflectionFallback()
        {
            Assert.That(PlugInManager.DisableGeneratedRegistriesSwitch, Is.EqualTo("HNMO.PlugIns.DisableGeneratedRegistries"));

            var asm = CreateAssemblyWithGeneratedRegistry(out var registryType);
            var hitCounterProp = registryType.GetProperty("InvocationCount", BindingFlags.Public | BindingFlags.Static)!;

            ResolveEventHandler resolver = (_, args) =>
                string.Equals(args.Name, asm.FullName, StringComparison.Ordinal) ? asm : null;
            AppDomain.CurrentDomain.AssemblyResolve += resolver;
            AppContext.SetSwitch(PlugInManager.DisableGeneratedRegistriesSwitch, true);
            try
            {
                var reflectedManager = CreateManager(out _);
                reflectedManager.DiscoverAndRegisterPlugIns(asm);
                Assert.That((int)hitCounterProp.GetValue(null)!, Is.EqualTo(0));

                AppContext.SetSwitch(PlugInManager.DisableGeneratedRegistriesSwitch, false);
                var registryManager = CreateManager(out _);
                registryManager.DiscoverAndRegisterPlugIns(asm);
                Assert.That((int)hitCounterProp.GetValue(null)!, Is.EqualTo(1));

                Assert.That(registryManager.KnownPlugInTypes.Select(t => t.GUID), Is.EqualTo(reflectedManager.KnownPlugInTypes.Select(t => t.GUID)));
            }
            finally
            {
                AppDomain.CurrentDomain.AssemblyResolve -= resolver;
                AppContext.SetSwitch(PlugInManager.DisableGeneratedRegistriesSwitch, false);
            }
        }

        [Test]
        public void DC003_RegisterPlugInAtPlugInPoint_WithoutGuid_ThrowsArgumentException()
        {
            var manager = CreateManager(out _);
            Assert.Throws<ArgumentException>(() => manager.RegisterPlugInAtPlugInPoint<IConfigPoint>(new NoGuidPlugIn()));
        }

        [Test]
        public void DC004_DiscoverAndRegisterPlugIns_DuplicateGuid_ThrowsBeforeRegistering()
        {
            var manager = CreateManager(out _);
            var asm = DynamicTestAssemblyFactory.CreateAssemblyWithDuplicateGuids(
                "DupGuidTestAssembly",
                "11111111-1111-1111-1111-111111111111");

            var ex = Assert.Throws<PlugInManager.DuplicatePlugInGuidException>(() => manager.DiscoverAndRegisterPlugIns(asm));
            Assert.That(ex!.Message, Does.Contain("11111111-1111-1111-1111-111111111111"));
            Assert.That(manager.KnownPlugInTypes, Is.Empty);
        }

        [Test]
        public void DC005_GuidLookup_IsCaseInsensitive()
        {
            var manager = CreateManager(out _);
            manager.RegisterPlugInAtPlugInPoint<IConfigPoint>(new ConfigurablePlugIn());
            var upper = Guid.Parse("744CD623-1811-46EE-ABB2-2E9C016F0102");
            var lower = Guid.Parse("744cd623-1811-46ee-abb2-2e9c016f0102");

            Assert.That(upper, Is.EqualTo(lower));
            Assert.That(manager.IsPlugInActive(typeof(ConfigurablePlugIn).GUID), Is.True);
        }

        [Test]
        public void EX001_EX002_EX003_ExternalAssemblyName_IsDisabledInCoreV1AndNeverLoadsOrThrows()
        {
            var pluginsDir = Path.Combine(AppContext.BaseDirectory, "plugins");
            Directory.CreateDirectory(pluginsDir);
            var dummyPath = Path.Combine(pluginsDir, "CustomSample.dll");
            File.WriteAllBytes(dummyPath, Array.Empty<byte>());

            try
            {
                var manager = CreateManager(out var loggerFactory);
                var known = new ConfigurablePlugIn();
                manager.RegisterPlugInAtPlugInPoint<IConfigPoint>(known);

                var configs = new[]
                {
                    new PlugInConfiguration { TypeId = Guid.NewGuid(), IsActive = true, ExternalAssemblyName = "CustomSample.dll" },
                    new PlugInConfiguration { TypeId = Guid.NewGuid(), IsActive = true, ExternalAssemblyName = "../Escape.dll" },
                    new PlugInConfiguration { TypeId = Guid.NewGuid(), IsActive = true, ExternalAssemblyName = "DoesNotExist.dll" },
                    new PlugInConfiguration { TypeId = typeof(ConfigurablePlugIn).GUID, IsActive = false },
                };

                var before = GetAssembliesOutsideTheFramework();
                Assert.DoesNotThrow(() => manager.ReadConfigurations(configs));

                var after = GetAssembliesOutsideTheFramework();
                Assert.That(after, Is.EquivalentTo(before));
                Assert.That(loggerFactory.Provider.HasWarningContaining("disabled"), Is.True);
                Assert.That(loggerFactory.Provider.HasWarningContaining("Unknown plug-in"), Is.True);
                Assert.That(manager.IsPlugInActive(typeof(ConfigurablePlugIn)), Is.False);
            }
            finally
            {
                if (File.Exists(dummyPath))
                {
                    File.Delete(dummyPath);
                }
            }
        }

        [Test]
        public void CS001_CustomPlugInSource_IsNeverCompiledAndSourceBodyNotLogged()
        {
            var before = GetAssembliesOutsideTheFramework();
            var manager = CreateManager(out var loggerFactory);
            const string secretBody = "public class NeverCompileToken987654 {}";

            manager.ReadConfigurations(new[]
            {
                new PlugInConfiguration
                {
                    TypeId = Guid.Parse("22222222-2222-2222-2222-222222222222"),
                    IsActive = true,
                    CustomPlugInSource = secretBody,
                },
            });

            var after = GetAssembliesOutsideTheFramework();
            Assert.That(after, Is.EquivalentTo(before));
            Assert.That(loggerFactory.Provider.HasWarningContaining("CustomPlugInSource"), Is.True);
            Assert.That(loggerFactory.Provider.HasWarningContaining("Unknown plug-in"), Is.True);
            Assert.That(loggerFactory.Provider.Entries.Any(e => e.Message.Contains(secretBody, StringComparison.Ordinal)), Is.False);
        }

        [Test]
        public void CF101_CF102_ReadConfigurations_IgnoresUnknownAndUnsubscribesPreviousConfigs()
        {
            var manager = CreateManager(out var loggerFactory);
            manager.RegisterPlugInAtPlugInPoint<IConfigPoint>(new ConfigurablePlugIn());

            var first = new PlugInConfiguration { TypeId = typeof(ConfigurablePlugIn).GUID, IsActive = true };
            var second = new PlugInConfiguration { TypeId = typeof(ConfigurablePlugIn).GUID, IsActive = false };

            manager.ReadConfigurations(new[]
            {
                new PlugInConfiguration { TypeId = Guid.Parse("A9BDA3E2-4EB6-45C3-B234-37C1819C0CB6"), IsActive = true },
                first,
            });
            Assert.That(loggerFactory.Provider.HasWarningContaining("Unknown plug-in"), Is.True);
            Assert.That(manager.IsPlugInActive(typeof(ConfigurablePlugIn)), Is.True);

            manager.ReadConfigurations(new[] { second });
            Assert.That(manager.IsPlugInActive(typeof(ConfigurablePlugIn)), Is.False);

            first.IsActive = true;
            Assert.That(manager.IsPlugInActive(typeof(ConfigurablePlugIn)), Is.False);
        }

        [Test]
        public void HR001_ApplyChangedConfiguration_ConfiguresBeforeActivating()
        {
            var manager = CreateManager(out _);
            var instance = new ConfigurablePlugIn();
            manager.RegisterPlugInAtPlugInPoint<IConfigPoint>(instance);
            manager.DeactivatePlugIn<ConfigurablePlugIn>();

            var events = new List<string>();
            manager.PlugInConfigurationChanged += (_, e) => events.Add($"cfg:{e.Configuration.GetConfiguration<SampleConfig>()?.Label}");
            manager.PlugInActivated += (_, _) => events.Add($"act:{instance.Configuration?.Label}");

            var change = new PlugInConfiguration { TypeId = typeof(ConfigurablePlugIn).GUID, IsActive = true };
            change.SetConfiguration(new SampleConfig { Label = "new" });

            var handled = manager.ApplyChangedConfiguration(typeof(PlugInConfiguration), Guid.Empty, change);

            Assert.That(handled, Is.True);
            Assert.That(events, Is.EqualTo(new[] { "cfg:new", "act:new" }));
            Assert.That(instance.SettingsChangedCount, Is.EqualTo(1));
            Assert.That(manager.IsPlugInActive(typeof(ConfigurablePlugIn)), Is.True);
            Assert.That(instance.Configuration?.Label, Is.EqualTo("new"));
        }

        [Test]
        public void HR002_HR003_ApplyChangedConfigurationAndRemovedConfiguration_HandleEmptyGuidAndJsonElement()
        {
            var manager = CreateManager(out _);
            manager.RegisterPlugInAtPlugInPoint<IConfigPoint>(new ConfigurablePlugIn());
            manager.DeactivatePlugIn<ConfigurablePlugIn>();

            var model = new PlugInConfiguration { TypeId = Guid.Empty, IsActive = true };
            Assert.That(manager.ApplyChangedConfiguration(typeof(PlugInConfiguration), typeof(ConfigurablePlugIn).GUID, model), Is.True);
            Assert.That(manager.IsPlugInActive(typeof(ConfigurablePlugIn)), Is.True);

            Assert.That(manager.ApplyRemovedConfiguration(typeof(string), typeof(ConfigurablePlugIn).GUID), Is.False);
            Assert.That(manager.IsPlugInActive(typeof(ConfigurablePlugIn)), Is.True);

            Assert.That(manager.ApplyRemovedConfiguration(typeof(PlugInConfiguration), typeof(ConfigurablePlugIn).GUID), Is.True);
            Assert.That(manager.IsPlugInActive(typeof(ConfigurablePlugIn)), Is.False);

            using var doc = JsonDocument.Parse($"{{\"TypeId\":\"{typeof(ConfigurablePlugIn).GUID}\",\"IsActive\":true}}");
            Assert.That(manager.ApplyChangedConfiguration(typeof(PlugInConfiguration), Guid.Empty, doc.RootElement), Is.True);
            Assert.That(manager.IsPlugInActive(typeof(ConfigurablePlugIn)), Is.True);
        }

        [Test]
        public void PG001_PG002_PG003_RuntimePolicyGate_ReconcilesTransitionsWithoutMutatingPersistedIsActive()
        {
            var manager = CreateManager(out _);
            manager.RegisterPlugInAtPlugInPoint<IConfigPoint>(new ConfigurablePlugIn());
            var guid = typeof(ConfigurablePlugIn).GUID;

            var config = new PlugInConfiguration { TypeId = guid, IsActive = true };
            config.SetConfiguration(new SampleConfig { Label = "observed" });
            manager.ReadConfigurations(new[] { config });

            var refreshedConfigs = new List<string?>();
            manager.PlugInConfigurationChanged += (_, e) => refreshedConfigs.Add(e.Configuration.GetConfiguration<SampleConfig>()?.Label);

            manager.SetRuntimePolicyGate(_ => false);
            Assert.That(manager.HasRuntimePolicyGate, Is.True);
            manager.ApplyRuntimePolicy();
            Assert.That(manager.IsPlugInActive(guid), Is.False);
            Assert.That(config.IsActive, Is.True);

            manager.SetRuntimePolicyGate(_ => true);
            manager.ApplyRuntimePolicy();
            Assert.That(manager.IsPlugInActive(guid), Is.True);
            Assert.That(refreshedConfigs, Is.EqualTo(new[] { "observed" }));

            // PG-002: blocked, then persisted IsActive becomes false -> policy flip to true must not re-enable.
            manager.SetRuntimePolicyGate(_ => false);
            manager.ApplyRuntimePolicy();
            config.IsActive = false;
            manager.SetRuntimePolicyGate(_ => true);
            manager.ApplyRuntimePolicy();
            Assert.That(manager.IsPlugInActive(guid), Is.False);

            // PG-003: blocked, then explicit deactivate clears blocked marker -> policy flip to true stays inactive.
            config.IsActive = true;
            manager.SetRuntimePolicyGate(_ => false);
            manager.ApplyRuntimePolicy();
            manager.DeactivatePlugIn(guid);
            manager.SetRuntimePolicyGate(_ => true);
            manager.ApplyRuntimePolicy();
            Assert.That(manager.IsPlugInActive(guid), Is.False);
        }

        [Test]
        public void CD001_DisposedContainer_IsNotRetainedByManager()
        {
            var manager = CreateManager(out _);
            var weakRef = CreateAndDisposeContainer(manager);

            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();

            Assert.That(weakRef.IsAlive, Is.False);
        }

        [Test]
        public void NM001_PlugInConfiguration_Name_ResolvesDisplayOrFallsBackToGuid()
        {
            var unknown = new PlugInConfiguration { TypeId = Guid.Parse("44444444-4444-4444-4444-444444444444") };
            Assert.That(unknown.Name, Is.EqualTo("44444444-4444-4444-4444-444444444444"));
            Assert.That(unknown.ToString(), Is.EqualTo("44444444-4444-4444-4444-444444444444"));

            var known = new PlugInConfiguration { TypeId = typeof(ConfigurablePlugIn).GUID };
            Assert.That(known.Name, Is.EqualTo("Configurable Sample"));
        }

        [Test]
        public void CC001_PlugInConfigurationExtensions_HandlesBlankJsonAndCustomConverters()
        {
            var blank = new PlugInConfiguration { CustomConfiguration = "   " };
            Assert.That(blank.GetConfiguration<SampleConfig>(), Is.Null);

            JsonConverterRegistry.ClearConverters();
            var initialVersion = JsonConverterRegistry.Version;
            JsonConverterRegistry.RegisterConverter(new JsonStringEnumConverter());
            Assert.That(JsonConverterRegistry.Version, Is.EqualTo(initialVersion + 1));
            Assert.That(JsonConverterRegistry.Converters, Has.Count.EqualTo(1));

            blank.SetConfiguration(new SampleConfig { Label = "hello" });
            Assert.That(blank.CustomConfiguration, Does.Contain("\n"));
            Assert.That(blank.GetConfiguration<SampleConfig>()?.Label, Is.EqualTo("hello"));

            JsonConverterRegistry.ClearConverters();
            Assert.That(JsonConverterRegistry.Converters, Is.Empty);
        }

        [Test]
        public async Task AuxiliaryContracts_PropertyChanged_TypeExtensions_SecretAttribute_LockAsync_And_AmbiguousCtor()
        {
            var changed = new List<string?>();
            var config = new PlugInConfiguration();
            config.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
            config.TypeId = Guid.NewGuid();
            config.CustomPlugInSource = "ignored";
            config.ExternalAssemblyName = "ignored.dll";
            config.IsActive = true;
            config.IsActive = true;
            config.CustomConfiguration = "{}";
            config.CustomConfiguration = "{}";
            Assert.That(changed, Is.EqualTo(new[] { "IsActive", "CustomConfiguration" }));

            Assert.That(typeof(ConfigurablePlugIn).GetCustomConfigurationType(), Is.EqualTo(typeof(SampleConfig)));
            Assert.That(typeof(int?).IsNullable(), Is.True);
            Assert.That(typeof(int?).GetTypeOfNullable(), Is.EqualTo(typeof(int)));
            Assert.That(typeof(SampleConfig).GetProperty(nameof(SampleConfig.ApiKey))!.GetCustomAttribute<SecretAttribute>(), Is.Not.Null);

            using var semaphore = new SemaphoreSlim(1, 1);
            using (await semaphore.LockAsync())
            {
                Assert.That(semaphore.CurrentCount, Is.EqualTo(0));
            }

            Assert.That(semaphore.CurrentCount, Is.EqualTo(1));

            var manager = CreateManager(out var loggerFactory);
            manager.RegisterPlugIn<IConfigPoint, AmbiguousCtorPlugIn>();
            Assert.That(loggerFactory.Provider.HasErrorContaining(nameof(AmbiguousCtorPlugIn)), Is.True);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static WeakReference CreateAndDisposeContainer(PlugInManager manager)
        {
            var container = new DisposableProbeContainer(manager, new RecordingLoggerFactory());
            container.Dispose();
            container.Dispose();
            return new WeakReference(container);
        }

        private static PlugInManager CreateManager(out RecordingLoggerFactory loggerFactory)
        {
            loggerFactory = new RecordingLoggerFactory();
            return new PlugInManager(null, loggerFactory, EmptyServiceProvider.Instance, null);
        }

        /// <summary>
        /// Gets the loaded assemblies which don't belong to .NET itself. Parts of .NET are loaded when they are first needed, and which test needs them first depends on the order of the tests.
        /// </summary>
        private static List<string> GetAssembliesOutsideTheFramework()
        {
            var framework = Path.GetDirectoryName(typeof(object).Assembly.Location)! + Path.DirectorySeparatorChar;
            return [.. AppDomain.CurrentDomain.GetAssemblies().Where(x => x.IsDynamic || !x.Location.StartsWith(framework, StringComparison.Ordinal)).Select(x => x.FullName!)];
        }

        private static Assembly CreateAssemblyWithGeneratedRegistry(out Type registryType)
        {
            var asmBuilder = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName("GeneratedRegistryProbe"), AssemblyBuilderAccess.Run);
            var module = asmBuilder.DefineDynamicModule("GeneratedRegistryProbe.dll");

            var typeBuilder = module.DefineType(
                "GeneratedProbePlugIn",
                TypeAttributes.Public | TypeAttributes.Class,
                typeof(object),
                new[] { typeof(IConfigPoint) });
            typeBuilder.SetCustomAttribute(new CustomAttributeBuilder(typeof(PlugInAttribute).GetConstructor(Type.EmptyTypes)!, Array.Empty<object>()));
            typeBuilder.SetCustomAttribute(new CustomAttributeBuilder(typeof(GuidAttribute).GetConstructor(new[] { typeof(string) })!, new object[] { "55555555-5555-5555-5555-555555555555" }));
            var pingMethod = typeBuilder.DefineMethod(
                nameof(IConfigPoint.Ping),
                MethodAttributes.Public | MethodAttributes.Virtual | MethodAttributes.Final | MethodAttributes.HideBySig | MethodAttributes.NewSlot,
                typeof(void),
                Type.EmptyTypes);
            pingMethod.GetILGenerator().Emit(OpCodes.Ret);
            typeBuilder.DefineMethodOverride(pingMethod, typeof(IConfigPoint).GetMethod(nameof(IConfigPoint.Ping))!);
            var plugInType = typeBuilder.CreateType()!;

            var regBuilder = module.DefineType(
                "GeneratedProbeRegistry",
                TypeAttributes.Public | TypeAttributes.Sealed | TypeAttributes.Class,
                typeof(object),
                new[] { typeof(IPlugInRegistry) });
            var countField = regBuilder.DefineField("_count", typeof(int), FieldAttributes.Private | FieldAttributes.Static);
            var regsField = regBuilder.DefineField("Registrations", typeof(PlugInRegistration[]), FieldAttributes.Public | FieldAttributes.Static);
            var prop = regBuilder.DefineProperty("InvocationCount", PropertyAttributes.None, typeof(int), Type.EmptyTypes);
            var propGetter = regBuilder.DefineMethod("get_InvocationCount", MethodAttributes.Public | MethodAttributes.Static | MethodAttributes.SpecialName | MethodAttributes.HideBySig, typeof(int), Type.EmptyTypes);
            var propIl = propGetter.GetILGenerator();
            propIl.Emit(OpCodes.Ldsfld, countField);
            propIl.Emit(OpCodes.Ret);
            prop.SetGetMethod(propGetter);

            var plugInsGetter = regBuilder.DefineMethod(
                "get_PlugIns",
                MethodAttributes.Public | MethodAttributes.Virtual | MethodAttributes.SpecialName | MethodAttributes.HideBySig,
                typeof(IReadOnlyList<PlugInRegistration>),
                Type.EmptyTypes);
            var il = plugInsGetter.GetILGenerator();
            il.Emit(OpCodes.Ldsfld, countField);
            il.Emit(OpCodes.Ldc_I4_1);
            il.Emit(OpCodes.Add);
            il.Emit(OpCodes.Stsfld, countField);
            il.Emit(OpCodes.Ldsfld, regsField);
            il.Emit(OpCodes.Ret);
            regBuilder.DefineMethodOverride(plugInsGetter, typeof(IPlugInRegistry).GetProperty(nameof(IPlugInRegistry.PlugIns))!.GetGetMethod()!);

            registryType = regBuilder.CreateType()!;
            var registerMethod = typeof(PlugInManager).GetMethod(nameof(PlugInManager.RegisterPlugIn))!.MakeGenericMethod(typeof(IConfigPoint), plugInType);
            registryType.GetField("Registrations", BindingFlags.Public | BindingFlags.Static)!.SetValue(
                null,
                new[] { new PlugInRegistration(plugInType, m => registerMethod.Invoke(m, null)) });

            var attrCtor = typeof(PlugInRegistryAttribute).GetConstructor(new[] { typeof(Type) })!;
            asmBuilder.SetCustomAttribute(new CustomAttributeBuilder(attrCtor, new object[] { registryType }));
            return asmBuilder;
        }

        private sealed class FakeNamedAssembly : Assembly
        {
            private readonly string _fullName;

            public FakeNamedAssembly(string fullName)
            {
                this._fullName = fullName;
            }

            public override string? FullName => this._fullName;
        }

        private sealed class DisposableProbeContainer : PlugInContainerBase<IConfigPoint>
        {
            public DisposableProbeContainer(PlugInManager manager, Microsoft.Extensions.Logging.ILoggerFactory loggerFactory)
                : base(manager, loggerFactory)
            {
            }
        }

        private sealed class SampleConfig
        {
            public string? Label { get; set; }

            [Secret]
            public string? ApiKey { get; set; }
        }

        private sealed class NoGuidPlugIn : IConfigPoint
        {
            public void Ping()
            {
            }
        }

        [Guid("744cd623-1811-46ee-abb2-2e9c016f0102")]
        [Display(Name = "Configurable Sample")]
        private sealed class ConfigurablePlugIn : IConfigPoint, ISupportCustomConfiguration<SampleConfig>
        {
            private SampleConfig? _configuration;

            public int SettingsChangedCount { get; private set; }

            public SampleConfig? Configuration
            {
                get => this._configuration;
                set
                {
                    this._configuration = value;
                    this.SettingsChangedCount++;
                }
            }

            public void Ping()
            {
            }
        }

        [Guid("41000000-0000-0000-0000-000000000002")]
        private sealed class AmbiguousCtorPlugIn : IConfigPoint
        {
            public AmbiguousCtorPlugIn(PlugInManager manager)
            {
                _ = manager;
            }

            public AmbiguousCtorPlugIn(Microsoft.Extensions.Logging.ILoggerFactory loggerFactory)
            {
                _ = loggerFactory;
            }

            public void Ping()
            {
            }
        }
    }
}

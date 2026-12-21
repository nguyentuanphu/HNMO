// <copyright file="PlugInsGeneratorsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.GeneratorsAndTelemetry.Tests;

using System.ComponentModel;
using System.Reflection;
using System.Runtime.CompilerServices;
using HNMO.PlugIns.Generators;
using Microsoft.CodeAnalysis;
using NUnit.Framework;

/// <summary>
/// Verification tests for <c>HNMO.PlugIns.Generators</c> covering vectors <c>PG-001</c> through <c>PG-009</c>.
/// </summary>
[TestFixture]
public sealed class PlugInsGeneratorsTests
{
    private const string PlugInFrameworkStubs = """
        namespace HNMO.PlugIns;

        using System;
        using System.Collections.Generic;
        using System.Threading.Tasks;

        [AttributeUsage(AttributeTargets.Class, Inherited = true)]
        public sealed class PlugInAttribute : Attribute
        {
        }

        [AttributeUsage(AttributeTargets.Interface)]
        public sealed class PlugInPointAttribute : Attribute
        {
            public PlugInPointAttribute(string name, string description)
            {
                this.Name = name;
                this.Description = description;
            }

            public string Name { get; }

            public string Description { get; }
        }

        [AttributeUsage(AttributeTargets.Interface)]
        public sealed class CustomPlugInContainerAttribute : Attribute
        {
            public CustomPlugInContainerAttribute(string name, string description)
            {
                this.Name = name;
                this.Description = description;
            }

            public string Name { get; }

            public string Description { get; }
        }

        [AttributeUsage(AttributeTargets.Assembly)]
        public sealed class PlugInRegistryAttribute : Attribute
        {
            public PlugInRegistryAttribute(Type registryType)
            {
                this.RegistryType = registryType;
            }

            public Type RegistryType { get; }
        }

        public interface IStrategyPlugIn<out TKey>
        {
            TKey Key { get; }
        }

        public sealed class PlugInManager
        {
            public List<object> ActivePlugIns { get; } = new();

            public List<(object PlugIn, Exception Error)> LoggedErrors { get; } = new();

            public List<(Type InterfaceType, Type PlugInType)> RegisteredPairs { get; } = new();

            public void RegisterPlugIn<TInterface, TPlugIn>()
                where TInterface : class
                where TPlugIn : class, TInterface
            {
                this.RegisteredPairs.Add((typeof(TInterface), typeof(TPlugIn)));
            }
        }

        public abstract class PlugInContainerBase<TPlugIn>
            where TPlugIn : class
        {
            protected PlugInContainerBase(PlugInManager manager)
            {
                this.Manager = manager;
            }

            public PlugInManager Manager { get; }

            protected IReadOnlyList<TPlugIn> SnapshotActivePlugIns()
            {
                var list = new List<TPlugIn>();
                foreach (var item in this.Manager.ActivePlugIns)
                {
                    if (item is TPlugIn typed)
                    {
                        list.Add(typed);
                    }
                }

                return list;
            }

            protected ValueTask<IReadOnlyList<TPlugIn>> SnapshotActivePlugInsAsync()
            {
                return new ValueTask<IReadOnlyList<TPlugIn>>(this.SnapshotActivePlugIns());
            }

            protected void LogPlugInError(TPlugIn plugIn, Exception ex)
            {
                this.Manager.LoggedErrors.Add((plugIn, ex));
            }
        }

        public static class PlugInProxyRegistry
        {
            private static readonly Dictionary<Type, Func<PlugInManager, object>> Factories = new();

            public static void Register<TInterface>(Func<PlugInManager, TInterface> factory)
                where TInterface : class
            {
                Factories[typeof(TInterface)] = m => factory(m);
            }

            public static object Create(Type interfaceType, PlugInManager manager)
            {
                return Factories[interfaceType](manager);
            }
        }

        public sealed record PlugInRegistration(Type PlugInType, Action<PlugInManager> Register);

        public interface IPlugInRegistry
        {
            IReadOnlyList<PlugInRegistration> PlugIns { get; }
        }
        """;

    [Test]
    public void Pg001_PlugInProxyGenerator_VoidMethodAndFirstCancelEventArgsOnly()
    {
        const string snippet = """
            namespace HNMO.Sample;
            using System.ComponentModel;
            using HNMO.PlugIns;

            public sealed class CustomCancelArgs : CancelEventArgs
            {
            }

            [PlugInPoint("Sample", "Sample point")]
            public interface ISampleEventPlugIn
            {
                void OnEvent(string @event, CustomCancelArgs firstCancel, CancelEventArgs secondCancel);
            }
            """;

        var compilation = RoslynCompilationHarness.CreateCompilation("HNMO.Sample", [PlugInFrameworkStubs, snippet]);
        var (runResult, outputCompilation, diagnostics) = RoslynCompilationHarness.RunGenerators(compilation, new PlugInProxyGenerator());

        Assert.That(diagnostics, Is.Empty);
        Assert.That(runResult.Results[0].GeneratedSources, Has.Length.EqualTo(1));

        var generated = runResult.Results[0].GeneratedSources[0];
        Assert.That(generated.HintName, Is.EqualTo("HNMO.Sample.ISampleEventPlugIn.Proxy.g.cs"));

        var code = generated.SourceText.ToString();
        Assert.That(code, Does.Contain("namespace HNMO.Sample;"));
        Assert.That(code, Does.Contain("[global::System.CodeDom.Compiler.GeneratedCode(\"HNMO.PlugIns.Generators.PlugInProxyGenerator\", \"1.0\")]"));
        Assert.That(code, Does.Contain("internal sealed class SampleEventPlugInProxy : global::HNMO.PlugIns.PlugInContainerBase<global::HNMO.Sample.ISampleEventPlugIn>, global::HNMO.Sample.ISampleEventPlugIn"));
        Assert.That(code, Does.Contain("this.SnapshotActivePlugIns()"));
        Assert.That(code, Does.Contain("if (!firstCancel.Cancel)"));
        Assert.That(code, Does.Not.Contain("secondCancel.Cancel"));
        Assert.That(code, Does.Contain("this.LogPlugInError(plugIn, ex);"));
        Assert.That(code, Does.Contain("global::HNMO.PlugIns.PlugInProxyRegistry.Register<global::HNMO.Sample.ISampleEventPlugIn>"));

        _ = RoslynCompilationHarness.EmitToPeBytes(outputCompilation);
    }

    [Test]
    public async Task Pg002_PlugInProxyGenerator_AsyncTaskAndValueTaskMethods()
    {
        const string snippet = """
            namespace HNMO.Sample;
            using System;
            using System.Collections.Generic;
            using System.Threading.Tasks;
            using HNMO.PlugIns;

            internal static class Outer
            {
                [PlugInPoint("Async", "Async point")]
                internal interface CustomAsyncHook
                {
                    Task RunTaskAsync(int count);

                    ValueTask RunValueTaskAsync();
                }
            }

            public sealed class RecordingAsyncHook : Outer.CustomAsyncHook
            {
                private readonly bool _fail;

                public RecordingAsyncHook(bool fail)
                {
                    this._fail = fail;
                }

                public List<string> Calls { get; } = new();

                public async Task RunTaskAsync(int count)
                {
                    await Task.Yield();
                    this.Calls.Add($"Task:{count}");
                    if (this._fail)
                    {
                        throw new InvalidOperationException("Async task boom");
                    }
                }

                public async ValueTask RunValueTaskAsync()
                {
                    await Task.Yield();
                    this.Calls.Add("ValueTask");
                    if (this._fail)
                    {
                        throw new InvalidOperationException("Async valuetask boom");
                    }
                }
            }
            """;

        var compilation = RoslynCompilationHarness.CreateCompilation("HNMO.Sample", [PlugInFrameworkStubs, snippet]);
        var (runResult, outputCompilation, diagnostics) = RoslynCompilationHarness.RunGenerators(compilation, new PlugInProxyGenerator());

        Assert.That(diagnostics, Is.Empty);
        var generated = runResult.Results[0].GeneratedSources[0];
        Assert.That(generated.HintName, Is.EqualTo("HNMO.Sample.Outer.CustomAsyncHook.Proxy.g.cs"));

        var code = generated.SourceText.ToString();
        Assert.That(code, Does.Contain("internal sealed class Outer_CustomAsyncHookProxy"));
        Assert.That(code, Does.Contain("public async global::System.Threading.Tasks.Task RunTaskAsync(int count)"));
        Assert.That(code, Does.Contain("public async global::System.Threading.Tasks.ValueTask RunValueTaskAsync()"));
        Assert.That(code, Does.Contain("this.SnapshotActivePlugInsAsync()"));

        var peBytes = RoslynCompilationHarness.EmitToPeBytes(outputCompilation);
        using var loaded = RoslynCompilationHarness.LoadAssembly(peBytes);
        RuntimeHelpers.RunModuleConstructor(loaded.Assembly.Modules.First().ModuleHandle);

        var managerType = loaded.Assembly.GetType("HNMO.PlugIns.PlugInManager", throwOnError: true)!;
        var registryType = loaded.Assembly.GetType("HNMO.PlugIns.PlugInProxyRegistry", throwOnError: true)!;
        var hookInterface = loaded.Assembly.GetType("HNMO.Sample.Outer+CustomAsyncHook", throwOnError: true)!;
        var implType = loaded.Assembly.GetType("HNMO.Sample.RecordingAsyncHook", throwOnError: true)!;

        dynamic manager = Activator.CreateInstance(managerType)!;
        dynamic h1 = Activator.CreateInstance(implType, [true])!;
        dynamic h2 = Activator.CreateInstance(implType, [false])!;
        manager.ActivePlugIns.Add((object)h1);
        manager.ActivePlugIns.Add((object)h2);

        var proxy = registryType.GetMethod("Create")!.Invoke(null, [hookInterface, (object)manager])!;
        var runTaskMethod = proxy.GetType().GetMethod("RunTaskAsync")!;
        var runValueTaskMethod = proxy.GetType().GetMethod("RunValueTaskAsync")!;

        await ((Task)runTaskMethod.Invoke(proxy, [5])!).ConfigureAwait(false);
        await ((ValueTask)runValueTaskMethod.Invoke(proxy, [])!).ConfigureAwait(false);

        Assert.That((IEnumerable<string>)h1.Calls, Is.EqualTo(new[] { "Task:5", "ValueTask" }));
        Assert.That((IEnumerable<string>)h2.Calls, Is.EqualTo(new[] { "Task:5", "ValueTask" }));
        Assert.That((int)manager.LoggedErrors.Count, Is.EqualTo(2));
    }

    [Test]
    public void Pg003_PlugInProxyGenerator_StrategyPlugInPointSkipped()
    {
        const string snippet = """
            namespace HNMO.Sample;
            using HNMO.PlugIns;

            [PlugInPoint("Strat", "Strategy")]
            public interface IKeyedPlugIn : IStrategyPlugIn<byte>
            {
                void Handle();
            }
            """;

        var compilation = RoslynCompilationHarness.CreateCompilation("HNMO.Sample", [PlugInFrameworkStubs, snippet]);
        var (runResult, _, diagnostics) = RoslynCompilationHarness.RunGenerators(compilation, new PlugInProxyGenerator());

        Assert.That(diagnostics, Is.Empty);
        Assert.That(runResult.GeneratedTrees, Is.Empty);
    }

    [Test]
    public void Pg004_PlugInProxyGenerator_UnsupportedInterfaceShapesSkipped()
    {
        string[] unsupportedSnippets =
        [
            "namespace HNMO.Sample; using HNMO.PlugIns; [PlugInPoint(\"G\", \"G\")] public interface IGen<T> { void Run(T item); }",
            "namespace HNMO.Sample; using HNMO.PlugIns; public class C { [PlugInPoint(\"P\", \"P\")] private interface IPriv { void Run(); } }",
            "namespace HNMO.Sample; using HNMO.PlugIns; public interface IBase { void BaseCall(); } [PlugInPoint(\"D\", \"D\")] public interface IDerived : IBase { void Call(); }",
            "namespace HNMO.Sample; using HNMO.PlugIns; [PlugInPoint(\"Prop\", \"Prop\")] public interface IWithProp { int Flag { get; } }",
            "namespace HNMO.Sample; using HNMO.PlugIns; [PlugInPoint(\"GM\", \"GM\")] public interface IGenMethod { void Run<T>(T x); }",
            "namespace HNMO.Sample; using HNMO.PlugIns; [PlugInPoint(\"Ref\", \"Ref\")] public interface IRefParam { void Run(ref int x); }",
            "namespace HNMO.Sample; using HNMO.PlugIns; [PlugInPoint(\"Ret\", \"Ret\")] public interface IBoolReturn { bool Check(); }",
        ];

        foreach (var snippet in unsupportedSnippets)
        {
            var compilation = RoslynCompilationHarness.CreateCompilation("HNMO.Sample", [PlugInFrameworkStubs, snippet]);
            var (runResult, _, diagnostics) = RoslynCompilationHarness.RunGenerators(compilation, new PlugInProxyGenerator());

            Assert.That(diagnostics, Is.Empty);
            Assert.That(runResult.GeneratedTrees, Is.Empty);
        }
    }

    [Test]
    public void Pg005_PlugInProxyGenerator_RuntimeBehaviouralIsolationAndCancel()
    {
        const string snippet = """
            namespace HNMO.Sample;
            using System;
            using System.Collections.Generic;
            using System.ComponentModel;
            using HNMO.PlugIns;

            public sealed class CustomCancelArgs : CancelEventArgs
            {
            }

            [PlugInPoint("Sample", "Sample point")]
            public interface ISampleEventPlugIn
            {
                void OnEvent(string @event, CustomCancelArgs firstCancel, CancelEventArgs secondCancel);
            }

            public sealed class TestPlugIn : ISampleEventPlugIn
            {
                private readonly List<string> _log;
                private readonly bool _throws;
                private readonly bool _setsFirstCancel;

                public TestPlugIn(string id, List<string> log, bool throws, bool setsFirstCancel)
                {
                    this.Id = id;
                    this._log = log;
                    this._throws = throws;
                    this._setsFirstCancel = setsFirstCancel;
                }

                public string Id { get; }

                public void OnEvent(string @event, CustomCancelArgs firstCancel, CancelEventArgs secondCancel)
                {
                    this._log.Add(this.Id);
                    secondCancel.Cancel = true;
                    if (this._setsFirstCancel)
                    {
                        firstCancel.Cancel = true;
                    }

                    if (this._throws)
                    {
                        throw new InvalidOperationException("P1 failure");
                    }
                }
            }
            """;

        var compilation = RoslynCompilationHarness.CreateCompilation("HNMO.Sample", [PlugInFrameworkStubs, snippet]);
        var (_, outputCompilation, diagnostics) = RoslynCompilationHarness.RunGenerators(compilation, new PlugInProxyGenerator());
        Assert.That(diagnostics, Is.Empty);

        var peBytes = RoslynCompilationHarness.EmitToPeBytes(outputCompilation);
        using var loaded = RoslynCompilationHarness.LoadAssembly(peBytes);
        RuntimeHelpers.RunModuleConstructor(loaded.Assembly.Modules.First().ModuleHandle);

        var managerType = loaded.Assembly.GetType("HNMO.PlugIns.PlugInManager", throwOnError: true)!;
        var registryType = loaded.Assembly.GetType("HNMO.PlugIns.PlugInProxyRegistry", throwOnError: true)!;
        var pointInterface = loaded.Assembly.GetType("HNMO.Sample.ISampleEventPlugIn", throwOnError: true)!;
        var plugInType = loaded.Assembly.GetType("HNMO.Sample.TestPlugIn", throwOnError: true)!;
        var customCancelType = loaded.Assembly.GetType("HNMO.Sample.CustomCancelArgs", throwOnError: true)!;

        var executedIds = new List<string>();
        var p0Inactive = Activator.CreateInstance(plugInType, ["P0", executedIds, false, false])!;
        var p1Throws = Activator.CreateInstance(plugInType, ["P1", executedIds, true, false])!;
        var p2Cancels = Activator.CreateInstance(plugInType, ["P2", executedIds, false, true])!;
        var p3Skipped = Activator.CreateInstance(plugInType, ["P3", executedIds, false, false])!;

        dynamic manager = Activator.CreateInstance(managerType)!;
        manager.ActivePlugIns.Add(p1Throws);
        manager.ActivePlugIns.Add(p2Cancels);
        manager.ActivePlugIns.Add(p3Skipped);
        _ = p0Inactive;

        object proxy = registryType.GetMethod("Create")!.Invoke(null, [pointInterface, (object)manager])!;
        object firstCancel = Activator.CreateInstance(customCancelType)!;
        var secondCancel = new CancelEventArgs();

        var onEventMethod = pointInterface.GetMethod("OnEvent")!;
        Assert.DoesNotThrow(() => onEventMethod.Invoke(proxy, ["tick", firstCancel, secondCancel]));

        Assert.That(executedIds, Is.EqualTo(new[] { "P1", "P2" }));
        Assert.That((int)manager.LoggedErrors.Count, Is.EqualTo(1));
        object faultedPlugIn = manager.LoggedErrors[0].Item1;
        Assert.That(faultedPlugIn, Is.SameAs(p1Throws));
    }

    [Test]
    public void Pg006_PlugInRegistryGenerator_DefinitionOrderAndInheritedAttribute()
    {
        const string snippet = """
            namespace HNMO.Sample;
            using System.Runtime.InteropServices;
            using HNMO.PlugIns;

            [PlugInPoint("P1", "P1")]
            [Guid("10000000-0000-0000-0000-000000000001")]
            public interface IPointOne
            {
                void A();
            }

            [CustomPlugInContainer("C1", "C1")]
            [Guid("10000000-0000-0000-0000-000000000002")]
            public interface ICustomRoot
            {
            }

            public interface ICustomSub : ICustomRoot
            {
                void B();
            }

            [PlugIn]
            public abstract class AbstractBasePlugIn : IPointOne
            {
                public abstract void A();
            }

            public static class Holder
            {
                [PlugIn]
                [Guid("10000000-0000-0000-0000-000000000004")]
                internal sealed class NestedPlugIn : IPointOne
                {
                    public void A()
                    {
                    }
                }
            }

            [Guid("10000000-0000-0000-0000-000000000003")]
            public sealed class ConcreteDerivedPlugIn : AbstractBasePlugIn, ICustomSub
            {
                public override void A()
                {
                }

                public void B()
                {
                }
            }
            """;

        var compilation = RoslynCompilationHarness.CreateCompilation("HNMO.Sample", [PlugInFrameworkStubs, snippet]);
        var (runResult, outputCompilation, diagnostics) = RoslynCompilationHarness.RunGenerators(compilation, new PlugInRegistryGenerator());

        Assert.That(diagnostics, Is.Empty);
        Assert.That(runResult.Results[0].GeneratedSources, Has.Length.EqualTo(1));
        var generated = runResult.Results[0].GeneratedSources[0];
        Assert.That(generated.HintName, Is.EqualTo("GeneratedPlugInRegistry.g.cs"));
        Assert.That(
            generated.SourceText.ToString(),
            Does.Contain("[assembly: global::HNMO.PlugIns.PlugInRegistry(typeof(global::HNMO.Sample.GeneratedPlugInRegistry))]"));

        var peBytes = RoslynCompilationHarness.EmitToPeBytes(outputCompilation);
        using var loaded = RoslynCompilationHarness.LoadAssembly(peBytes);

        var registryAttrType = loaded.Assembly.GetType("HNMO.PlugIns.PlugInRegistryAttribute", throwOnError: true)!;
        dynamic? asmAttr = loaded.Assembly.GetCustomAttribute(registryAttrType);
        Assert.That(asmAttr, Is.Not.Null);

        Type registryImplType = asmAttr!.RegistryType;
        Assert.That(registryImplType.FullName, Is.EqualTo("HNMO.Sample.GeneratedPlugInRegistry"));

        object registryInstance = Activator.CreateInstance(registryImplType)!;
        var managerType = loaded.Assembly.GetType("HNMO.PlugIns.PlugInManager", throwOnError: true)!;

        var discoveredOrder = new List<(string PlugInType, List<string> Interfaces)>();
        var plugInsEnumerable = (System.Collections.IEnumerable)registryImplType.GetProperty("PlugIns")!.GetValue(registryInstance)!;
        foreach (var reg in plugInsEnumerable)
        {
            dynamic tempManager = Activator.CreateInstance(managerType)!;
            var regType = reg.GetType();
            var plugInType = (Type)regType.GetProperty("PlugInType")!.GetValue(reg)!;
            var registerDelegate = (Delegate)regType.GetProperty("Register")!.GetValue(reg)!;
            registerDelegate.DynamicInvoke((object)tempManager);

            var ifaces = new List<string>();
            foreach (var pair in tempManager.RegisteredPairs)
            {
                ifaces.Add(((Type)pair.Item1).FullName!.Replace('+', '.'));
            }

            discoveredOrder.Add((plugInType.FullName!.Replace('+', '.'), ifaces));
        }

        Assert.That(discoveredOrder, Has.Count.EqualTo(3));
        Assert.That(discoveredOrder[0].PlugInType, Is.EqualTo("HNMO.Sample.AbstractBasePlugIn"));
        Assert.That(discoveredOrder[0].Interfaces, Is.EqualTo(new[] { "HNMO.Sample.IPointOne" }));

        Assert.That(discoveredOrder[1].PlugInType, Is.EqualTo("HNMO.Sample.ConcreteDerivedPlugIn"));
        Assert.That(discoveredOrder[1].Interfaces, Is.EqualTo(new[] { "HNMO.Sample.IPointOne", "HNMO.Sample.ICustomRoot" }));

        Assert.That(discoveredOrder[2].PlugInType, Is.EqualTo("HNMO.Sample.Holder.NestedPlugIn"));
        Assert.That(discoveredOrder[2].Interfaces, Is.EqualTo(new[] { "HNMO.Sample.IPointOne" }));
    }

    [Test]
    public void Pg007_PlugInRegistryGenerator_AllOrNothingFallbackOnPrivateOrGenericPlugIn()
    {
        string[] cases =
        [
            "namespace HNMO.Sample; using HNMO.PlugIns; [PlugInPoint(\"P\", \"P\")] public interface IP { void A(); } [PlugIn] public sealed class ValidPlugIn : IP { public void A() { } } public class Host { [PlugIn] private sealed class HiddenPlugIn : IP { public void A() { } } }",
            "namespace HNMO.Sample; using HNMO.PlugIns; [PlugInPoint(\"P\", \"P\")] public interface IP { void A(); } [PlugIn] public sealed class ValidPlugIn : IP { public void A() { } } [PlugIn] public sealed class GenericPlugIn<T> : IP { public void A() { } }",
        ];

        foreach (var snippet in cases)
        {
            var compilation = RoslynCompilationHarness.CreateCompilation("HNMO.Sample", [PlugInFrameworkStubs, snippet]);
            var (runResult, _, diagnostics) = RoslynCompilationHarness.RunGenerators(compilation, new PlugInRegistryGenerator());

            Assert.That(diagnostics, Is.Empty);
            Assert.That(runResult.GeneratedTrees, Is.Empty);
        }
    }

    [Test]
    public void Pg008_PlugInRegistryGenerator_ZeroPlugInsEmitsNothingWhileProxyStillEmits()
    {
        const string snippet = """
            namespace HNMO.Empty;
            using HNMO.PlugIns;

            [PlugInPoint("P", "P")]
            public interface IOnlyPoint
            {
                void A();
            }
            """;

        var compilation = RoslynCompilationHarness.CreateCompilation("HNMO.Empty", [PlugInFrameworkStubs, snippet]);
        var (runResult, _, diagnostics) = RoslynCompilationHarness.RunGenerators(
            compilation,
            new PlugInProxyGenerator(),
            new PlugInRegistryGenerator());

        Assert.That(diagnostics, Is.Empty);
        var proxySources = runResult.Results[0].GeneratedSources;
        var registrySources = runResult.Results[1].GeneratedSources;

        Assert.That(proxySources, Has.Length.EqualTo(1));
        Assert.That(registrySources, Is.Empty);
    }

    [Test]
    public void Pg009_PlugInRegistryGenerator_InvalidIdentifierAssemblyNameUsesGlobalNamespace()
    {
        const string snippet = """
            namespace HNMO.Sample;
            using HNMO.PlugIns;

            [PlugIn]
            public sealed class StandalonePlugIn
            {
            }
            """;

        var compilation = RoslynCompilationHarness.CreateCompilation("dynamic.test-assembly", [PlugInFrameworkStubs, snippet]);
        var (runResult, outputCompilation, diagnostics) = RoslynCompilationHarness.RunGenerators(compilation, new PlugInRegistryGenerator());

        Assert.That(diagnostics, Is.Empty);
        var code = runResult.Results[0].GeneratedSources[0].SourceText.ToString();
        Assert.That(code, Does.Contain("[assembly: global::HNMO.PlugIns.PlugInRegistry(typeof(global::GeneratedPlugInRegistry))]"));
        Assert.That(code, Does.Not.Contain("namespace dynamic.test-assembly"));

        var peBytes = RoslynCompilationHarness.EmitToPeBytes(outputCompilation);
        using var loaded = RoslynCompilationHarness.LoadAssembly(peBytes);
        var globalRegistryType = loaded.Assembly.GetType("GeneratedPlugInRegistry", throwOnError: true);
        Assert.That(globalRegistryType, Is.Not.Null);
        Assert.That(globalRegistryType!.Namespace, Is.Null);
    }
}

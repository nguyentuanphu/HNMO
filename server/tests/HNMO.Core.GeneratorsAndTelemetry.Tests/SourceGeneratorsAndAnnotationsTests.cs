// <copyright file="SourceGeneratorsAndAnnotationsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.GeneratorsAndTelemetry.Tests;

using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Versioning;
using HNMO.Annotations;
using HNMO.SourceGenerators;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using NUnit.Framework;

/// <summary>
/// Verification tests for <c>HNMO.Annotations</c> and <c>HNMO.SourceGenerators</c> covering vectors <c>SG-001</c> through <c>SG-011</c>.
/// </summary>
[TestFixture]
public sealed class SourceGeneratorsAndAnnotationsTests
{
    private const string DataModelCloneSupportStubs = """
        namespace HNMO.DataModel.Configuration
        {
            public class GameConfiguration
            {
                public System.Collections.Generic.Dictionary<object, object> MappedObjects { get; } = new();
            }

            public class ExitGate
            {
                public int Code { get; set; }
            }
        }

        namespace HNMO.DataModel
        {
            using System.Collections.Generic;
            using HNMO.DataModel.Configuration;

            public interface IAssignable
            {
                void AssignValuesOf(object other, GameConfiguration gameConfiguration);
            }

            public interface IAssignable<in T>
            {
                void AssignValuesOf(T other, GameConfiguration gameConfiguration);
            }

            public interface ICloneable<out T>
            {
                T Clone(GameConfiguration gameConfiguration);
            }

            public static class AssignableExtensions
            {
                public static int ValueCollectionCalls { get; set; }
                public static int ReferenceCollectionCalls { get; set; }

                public static void AssignCollection<T>(this ICollection<T> target, ICollection<T> source)
                    where T : struct
                {
                    ValueCollectionCalls++;
                    target.Clear();
                    foreach (var item in source)
                    {
                        target.Add(item);
                    }
                }

                public static void AssignCollection<T>(this ICollection<T> target, ICollection<T> source, GameConfiguration gameConfiguration)
                    where T : class
                {
                    ReferenceCollectionCalls++;
                    target.Clear();
                    foreach (var item in source)
                    {
                        target.Add(gameConfiguration.GetObjectOfConfig(item)!);
                    }
                }
            }

            public static class GameConfigurationHelper
            {
                public static T? GetObjectOfConfig<T>(this GameConfiguration config, T? source)
                    where T : class
                {
                    if (source is null)
                    {
                        return null;
                    }

                    return config.MappedObjects.TryGetValue(source, out var mapped) ? (T)mapped : source;
                }
            }
        }
        """;

    private const string ChatCommandSupportStubs = """
        namespace HNMO.GameLogic.PlugIns.ChatCommands;

        using System;
        using System.Collections.Generic;
        using System.ComponentModel.DataAnnotations;

        public enum ChatCommandValueReference
        {
            None = 0,
            Item = 1,
        }

        public abstract class ArgumentsBase
        {
        }

        [AttributeUsage(AttributeTargets.Property)]
        public sealed class ArgumentAttribute : Attribute
        {
            public ArgumentAttribute(string shortName, bool isRequired = true)
            {
                this.ShortName = shortName;
                this.IsRequired = isRequired;
            }

            public string ShortName { get; }

            public bool IsRequired { get; }
        }

        [AttributeUsage(AttributeTargets.Property)]
        public sealed class ValidValuesAttribute : Attribute
        {
            public ValidValuesAttribute(params string[] validValues)
            {
                this.ValidValues = validValues;
            }

            public IReadOnlyList<string> ValidValues { get; }
        }

        [AttributeUsage(AttributeTargets.Property)]
        public sealed class ValueReferenceAttribute : Attribute
        {
            public ValueReferenceAttribute(ChatCommandValueReference kind)
            {
                this.Kind = kind;
            }

            public ChatCommandValueReference Kind { get; }

            public string? GroupWith { get; set; }
        }

        public sealed record ChatCommandArgumentProperty(
            string Name,
            Type Type,
            ArgumentAttribute? Argument,
            ValidValuesAttribute? ValidValues,
            RangeAttribute? Range,
            ValueReferenceAttribute? ValueReference,
            Action<ArgumentsBase, object?> SetValue);

        public static class ChatCommandArguments
        {
            public static List<(Type Type, IReadOnlyList<ChatCommandArgumentProperty> Properties)> Registrations { get; } = new();

            public static void Register(Type type, IReadOnlyList<ChatCommandArgumentProperty> properties)
            {
                Registrations.Add((type, properties));
            }
        }
        """;

    [Test]
    public void Sg001_AnnotationsAttributeMetadata_MatchesPublicContract()
    {
        var annotationsAssembly = typeof(CloneableAttribute).Assembly;
        Assert.That(annotationsAssembly.GetName().Name, Is.EqualTo("HNMO.Annotations"));

        var tfmAttr = annotationsAssembly.GetCustomAttribute<TargetFrameworkAttribute>();
        Assert.That(tfmAttr, Is.Not.Null);
        Assert.That(tfmAttr!.FrameworkName, Is.EqualTo(".NETStandard,Version=v2.0"));

        AssertAttributeShape(typeof(CloneableAttribute), AttributeTargets.Class, inherited: false, allowMultiple: false);
        AssertAttributeShape(typeof(IgnoreWhenCloningAttribute), AttributeTargets.Property, inherited: true, allowMultiple: false);
        AssertAttributeShape(typeof(TypeNameFactoryAttribute), AttributeTargets.Method, inherited: true, allowMultiple: false);
    }

    [Test]
    public void Sg002_CloneableGenerator_RootClassAndPropertyKinds()
    {
        const string snippet = """
            namespace HNMO.DataModel.Configuration;
            using System.Collections.Generic;
            using HNMO.Annotations;

            [Cloneable]
            public partial class SampleRoot
            {
                public short Number { get; set; }

                [IgnoreWhenCloning]
                public string? CachedTag { get; set; }

                public string ReadOnlyCode => "R";

                public virtual ExitGate? Target { get; set; }

                public virtual ICollection<int> Slots { get; protected set; } = new List<int>();

                public virtual ICollection<ExitGate> Gates { get; protected set; } = new List<ExitGate>();
            }
            """;

        var compilation = RoslynCompilationHarness.CreateCompilation("HNMO.DataModel", [DataModelCloneSupportStubs, snippet]);
        var (runResult, outputCompilation, diagnostics) = RoslynCompilationHarness.RunGenerators(compilation, new CloneableGenerator());

        Assert.That(diagnostics, Is.Empty);
        Assert.That(runResult.GeneratedTrees, Has.Length.EqualTo(1));

        var emittedCode = runResult.GeneratedTrees[0].GetText().ToString();
        Assert.That(emittedCode, Does.Contain("namespace HNMO.DataModel.Configuration;"));
        Assert.That(emittedCode, Does.Not.Contain("#nullable enable"));
        Assert.That(emittedCode, Does.Contain("public partial class SampleRoot : IAssignable, IAssignable<SampleRoot>, ICloneable<SampleRoot>"));
        Assert.That(emittedCode, Does.Contain("public virtual SampleRoot Clone(GameConfiguration gameConfiguration)"));
        Assert.That(emittedCode, Does.Contain("public virtual void AssignValuesOf(object other, GameConfiguration gameConfiguration)"));
        Assert.That(emittedCode, Does.Contain("public virtual void AssignValuesOf(SampleRoot other, GameConfiguration gameConfiguration)"));
        Assert.That(emittedCode, Does.Not.Contain("base.AssignValuesOf"));
        Assert.That(emittedCode, Does.Not.Contain("CachedTag"));
        Assert.That(emittedCode, Does.Not.Contain("ReadOnlyCode"));

        var idxNumber = emittedCode.IndexOf("this.Number = other.Number;", StringComparison.Ordinal);
        var idxTarget = emittedCode.IndexOf("this.Target = gameConfiguration.GetObjectOfConfig(other.Target);", StringComparison.Ordinal);
        var idxSlots = emittedCode.IndexOf("this.Slots.AssignCollection(other.Slots);", StringComparison.Ordinal);
        var idxGates = emittedCode.IndexOf("this.Gates.AssignCollection(other.Gates, gameConfiguration);", StringComparison.Ordinal);

        Assert.That(idxNumber, Is.GreaterThan(0));
        Assert.That(idxTarget, Is.GreaterThan(idxNumber));
        Assert.That(idxSlots, Is.GreaterThan(idxTarget));
        Assert.That(idxGates, Is.GreaterThan(idxSlots));

        var peBytes = RoslynCompilationHarness.EmitToPeBytes(outputCompilation);
        using var loaded = RoslynCompilationHarness.LoadAssembly(peBytes);
        var sampleType = loaded.Assembly.GetType("HNMO.DataModel.Configuration.SampleRoot", throwOnError: true)!;
        var configType = loaded.Assembly.GetType("HNMO.DataModel.Configuration.GameConfiguration", throwOnError: true)!;
        var gateType = loaded.Assembly.GetType("HNMO.DataModel.Configuration.ExitGate", throwOnError: true)!;

        dynamic originalGate = Activator.CreateInstance(gateType)!;
        originalGate.Code = 10;
        dynamic mappedGate = Activator.CreateInstance(gateType)!;
        mappedGate.Code = 99;

        dynamic config = Activator.CreateInstance(configType)!;
        config.MappedObjects[(object)originalGate] = (object)mappedGate;

        dynamic source = Activator.CreateInstance(sampleType)!;
        source.Number = (short)42;
        source.CachedTag = "transient-secret";
        source.Target = originalGate;
        source.Slots.Add(7);
        source.Slots.Add(8);
        source.Gates.Add(originalGate);

        dynamic clone = source.Clone(config);
        Assert.That((short)clone.Number, Is.EqualTo((short)42));
        Assert.That((string?)clone.CachedTag, Is.Null);
        Assert.That((object)clone.Target, Is.SameAs((object)mappedGate));
        Assert.That((IEnumerable<int>)clone.Slots, Is.EqualTo(new[] { 7, 8 }));
        Assert.That((int)clone.Gates.Count, Is.EqualTo(1));
    }

    [Test]
    public void Sg003_CloneableGenerator_InheritedCloneableAndProtectedConstructor()
    {
        const string snippet = """
            namespace HNMO.DataModel.Configuration;
            using HNMO.Annotations;

            [Cloneable]
            public partial class BaseEndpoint
            {
                protected BaseEndpoint()
                {
                }

                public int Port { get; set; }
            }

            [Cloneable]
            public partial class DerivedEndpoint : BaseEndpoint
            {
                public int AltPort { get; set; }
            }
            """;

        var compilation = RoslynCompilationHarness.CreateCompilation("HNMO.DataModel", [DataModelCloneSupportStubs, snippet]);
        var (runResult, outputCompilation, diagnostics) = RoslynCompilationHarness.RunGenerators(compilation, new CloneableGenerator());

        Assert.That(diagnostics, Is.Empty);
        Assert.That(runResult.GeneratedTrees, Has.Length.EqualTo(2));

        var baseCode = runResult.GeneratedTrees.Single(t => t.FilePath.Contains("BaseEndpoint_Cloneable", StringComparison.Ordinal)).GetText().ToString();
        var derivedCode = runResult.GeneratedTrees.Single(t => t.FilePath.Contains("DerivedEndpoint_Cloneable", StringComparison.Ordinal)).GetText().ToString();

        Assert.That(baseCode, Does.Contain("public virtual BaseEndpoint Clone(GameConfiguration gameConfiguration)"));
        Assert.That(baseCode, Does.Contain("public virtual void AssignValuesOf(object other, GameConfiguration gameConfiguration)"));
        Assert.That(baseCode, Does.Not.Contain("base.AssignValuesOf"));

        Assert.That(derivedCode, Does.Contain("public override DerivedEndpoint Clone(GameConfiguration gameConfiguration)"));
        Assert.That(derivedCode, Does.Contain("public override void AssignValuesOf(object other, GameConfiguration gameConfiguration)"));
        Assert.That(derivedCode, Does.Contain("public virtual void AssignValuesOf(DerivedEndpoint other, GameConfiguration gameConfiguration)"));
        Assert.That(derivedCode, Does.Contain("base.AssignValuesOf(other, gameConfiguration);"));
        Assert.That(derivedCode, Does.Contain("this.AltPort = other.AltPort;"));
        Assert.That(derivedCode, Does.Not.Contain("this.Port = other.Port;"));

        var peBytes = RoslynCompilationHarness.EmitToPeBytes(outputCompilation);
        using var loaded = RoslynCompilationHarness.LoadAssembly(peBytes);
        var derivedType = loaded.Assembly.GetType("HNMO.DataModel.Configuration.DerivedEndpoint", throwOnError: true)!;
        var configType = loaded.Assembly.GetType("HNMO.DataModel.Configuration.GameConfiguration", throwOnError: true)!;

        dynamic config = Activator.CreateInstance(configType)!;
        dynamic source = Activator.CreateInstance(derivedType)!;
        source.Port = 55901;
        source.AltPort = 55902;

        dynamic cloned = source.Clone(config);
        Assert.That((int)cloned.Port, Is.EqualTo(55901));
        Assert.That((int)cloned.AltPort, Is.EqualTo(55902));
    }

    [Test]
    public void Sg004_TypeNameFactoryGenerator_MaximalConstructorAndNullablePassThrough()
    {
        const string snippet = """
            namespace HNMO.Sample;
            using HNMO.Annotations;

            public interface IHandler
            {
                int SelectedArity { get; }
            }

            public sealed class Settings
            {
            }

            public sealed class DefaultHandler : IHandler
            {
                public DefaultHandler()
                {
                    this.SelectedArity = 0;
                }

                public int SelectedArity { get; }
            }

            public sealed class RichHandler : IHandler
            {
                public RichHandler()
                {
                    this.SelectedArity = 0;
                }

                public RichHandler(Settings settings)
                {
                    this.SelectedArity = 1;
                    this.ReceivedSettings = settings;
                }

                public int SelectedArity { get; }

                public Settings? ReceivedSettings { get; }
            }

            internal static partial class HandlerFactory
            {
                [TypeNameFactory]
                public static partial IHandler? Create(string typeName, Settings? settings);
            }
            """;

        var compilation = RoslynCompilationHarness.CreateCompilation("HNMO.Sample", [snippet]);
        var (runResult, outputCompilation, diagnostics) = RoslynCompilationHarness.RunGenerators(compilation, new TypeNameFactoryGenerator());

        Assert.That(diagnostics, Is.Empty);
        Assert.That(runResult.Results[0].GeneratedSources, Has.Length.EqualTo(1));
        var generated = runResult.Results[0].GeneratedSources[0];
        Assert.That(generated.HintName, Is.EqualTo("HNMO.Sample.HandlerFactory.Create.g.cs"));

        var sourceText = generated.SourceText.ToString();
        Assert.That(sourceText, Does.Contain("public static partial global::HNMO.Sample.IHandler? Create(string @typeName, global::HNMO.Sample.Settings? @settings)"));
        Assert.That(sourceText, Does.Contain("@settings!"));

        var defaultIdx = sourceText.IndexOf("\"HNMO.Sample.DefaultHandler\"", StringComparison.Ordinal);
        var richIdx = sourceText.IndexOf("\"HNMO.Sample.RichHandler\"", StringComparison.Ordinal);
        Assert.That(defaultIdx, Is.GreaterThan(0));
        Assert.That(richIdx, Is.GreaterThan(defaultIdx));

        var peBytes = RoslynCompilationHarness.EmitToPeBytes(outputCompilation);
        using var loaded = RoslynCompilationHarness.LoadAssembly(peBytes);
        var factoryType = loaded.Assembly.GetType("HNMO.Sample.HandlerFactory", throwOnError: true)!;
        var settingsType = loaded.Assembly.GetType("HNMO.Sample.Settings", throwOnError: true)!;
        var createMethod = factoryType.GetMethod("Create", BindingFlags.Public | BindingFlags.Static)!;

        var settingsInstance = Activator.CreateInstance(settingsType)!;
        dynamic? defaultCreated = createMethod.Invoke(null, ["HNMO.Sample.DefaultHandler", settingsInstance]);
        dynamic? richCreated = createMethod.Invoke(null, ["HNMO.Sample.RichHandler", null]);
        var unknownCreated = createMethod.Invoke(null, ["HNMO.Sample.DoesNotExist", settingsInstance]);

        Assert.That(defaultCreated, Is.Not.Null);
        Assert.That((int)defaultCreated!.SelectedArity, Is.EqualTo(0));
        Assert.That(richCreated, Is.Not.Null);
        Assert.That((int)richCreated!.SelectedArity, Is.EqualTo(1));
        Assert.That(unknownCreated, Is.Null);
    }

    [Test]
    public void Sg005_TypeNameFactoryGenerator_NestedTypesExclusionsAndAssemblyQualifiedName()
    {
        const string snippet = """
            namespace HNMO.Sample;
            using HNMO.Annotations;

            public interface IWorker
            {
            }

            public static class Container
            {
                internal sealed class NestedWorker : IWorker
                {
                }

                private sealed class PrivateWorker : IWorker
                {
                }
            }

            public abstract class AbstractWorker : IWorker
            {
            }

            public sealed class GenericWorker<T> : IWorker
            {
            }

            public sealed class UnmatchedCtorWorker : IWorker
            {
                public UnmatchedCtorWorker(int unsupported)
                {
                }
            }

            public partial class WorkerFactory
            {
                [TypeNameFactory]
                internal static partial IWorker? Create(string name);
            }
            """;

        var compilation = RoslynCompilationHarness.CreateCompilation("HNMO.Sample", [snippet]);
        var (runResult, outputCompilation, diagnostics) = RoslynCompilationHarness.RunGenerators(compilation, new TypeNameFactoryGenerator());

        Assert.That(diagnostics, Is.Empty);
        var sourceText = runResult.Results[0].GeneratedSources[0].SourceText.ToString();
        Assert.That(sourceText, Does.Contain("\"HNMO.Sample.Container+NestedWorker\""));
        Assert.That(sourceText, Does.Not.Contain("PrivateWorker"));
        Assert.That(sourceText, Does.Not.Contain("AbstractWorker"));
        Assert.That(sourceText, Does.Not.Contain("GenericWorker"));
        Assert.That(sourceText, Does.Not.Contain("UnmatchedCtorWorker"));

        var peBytes = RoslynCompilationHarness.EmitToPeBytes(outputCompilation);
        using var loaded = RoslynCompilationHarness.LoadAssembly(peBytes);
        var factoryType = loaded.Assembly.GetType("HNMO.Sample.WorkerFactory", throwOnError: true)!;
        var createMethod = factoryType.GetMethod("Create", BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static)!;

        var validWorker = createMethod.Invoke(null, ["HNMO.Sample.Container+NestedWorker"]);
        var asmQualifiedWorker = createMethod.Invoke(null, ["HNMO.Sample.Container+NestedWorker, HNMO.Sample"]);
        var emptyWorker = createMethod.Invoke(null, [string.Empty]);

        Assert.That(validWorker, Is.Not.Null);
        Assert.That(validWorker!.GetType().FullName, Is.EqualTo("HNMO.Sample.Container+NestedWorker"));
        Assert.That(asmQualifiedWorker, Is.Null);
        Assert.That(emptyWorker, Is.Null);
    }

    [Test]
    public void Sg006_TypeNameFactoryGenerator_InvalidMethodShapesSkipped()
    {
        string[] invalidSnippets =
        [
            "using HNMO.Annotations; public partial class F { [TypeNameFactory] public partial object? Create(string t); }",
            "using HNMO.Annotations; public static partial class F { [TypeNameFactory] public static partial object? Create(int id); }",
            "using HNMO.Annotations; public static partial class F { [TypeNameFactory] public static partial object? Create(); }",
            "using HNMO.Annotations; public partial class Outer { public static partial class Inner { [TypeNameFactory] public static partial object? Create(string t); } }",
        ];

        foreach (var snippet in invalidSnippets)
        {
            var compilation = RoslynCompilationHarness.CreateCompilation("HNMO.InvalidFactory", [snippet]);
            var (runResult, _, diagnostics) = RoslynCompilationHarness.RunGenerators(compilation, new TypeNameFactoryGenerator());

            Assert.That(diagnostics, Is.Empty);
            Assert.That(runResult.GeneratedTrees, Is.Empty);
        }
    }

    [Test]
    public void Sg007_ChatCommandArgumentsGenerator_HierarchyOrderAndInheritedAttributes()
    {
        const string snippet = """
            namespace HNMO.GameLogic.PlugIns.ChatCommands;
            using System.ComponentModel.DataAnnotations;

            public class BaseArgs : ArgumentsBase
            {
                [Argument("b", false)]
                [Range(1, 10)]
                public virtual int Count { get; set; }

                public string BaseNote { get; set; } = string.Empty;
            }

            public sealed class DerivedArgs : BaseArgs
            {
                [Argument("t")]
                [ValidValues("on", "off")]
                public string Mode { get; set; } = "on";

                public override int Count
                {
                    get => base.Count;
                    set => base.Count = value;
                }

                [ValueReference(ChatCommandValueReference.Item, GroupWith = "ItemNumber")]
                public byte ItemGroup { get; set; }
            }
            """;

        var compilation = RoslynCompilationHarness.CreateCompilation("HNMO.GameLogic", [ChatCommandSupportStubs, snippet]);
        var (runResult, outputCompilation, diagnostics) = RoslynCompilationHarness.RunGenerators(compilation, new ChatCommandArgumentsGenerator());

        Assert.That(diagnostics, Is.Empty);
        Assert.That(runResult.Results[0].GeneratedSources, Has.Length.EqualTo(1));
        var generated = runResult.Results[0].GeneratedSources[0];
        Assert.That(generated.HintName, Is.EqualTo("GeneratedChatCommandArguments.g.cs"));

        var code = generated.SourceText.ToString();
        Assert.That(code, Does.Contain("namespace HNMO.GameLogic;"));
        Assert.That(code, Does.Contain("[global::System.Runtime.CompilerServices.ModuleInitializer]"));

        var peBytes = RoslynCompilationHarness.EmitToPeBytes(outputCompilation);
        using var loaded = RoslynCompilationHarness.LoadAssembly(peBytes);
        var generatedClass = loaded.Assembly.GetType("HNMO.GameLogic.GeneratedChatCommandArguments", throwOnError: true)!;
        RuntimeHelpers.RunModuleConstructor(generatedClass.Module.ModuleHandle);

        var registryHost = loaded.Assembly.GetType("HNMO.GameLogic.PlugIns.ChatCommands.ChatCommandArguments", throwOnError: true)!;
        dynamic registrations = registryHost.GetProperty("Registrations", BindingFlags.Public | BindingFlags.Static)!.GetValue(null)!;

        var registeredTypeNames = new List<string>();
        dynamic? derivedProps = null;
        foreach (var entry in registrations)
        {
            Type entryType = entry.Item1;
            registeredTypeNames.Add(entryType.FullName!);
            if (entryType.FullName == "HNMO.GameLogic.PlugIns.ChatCommands.DerivedArgs")
            {
                derivedProps = entry.Item2;
            }
        }

        Assert.That(
            registeredTypeNames,
            Is.EqualTo(new[]
            {
                "HNMO.GameLogic.PlugIns.ChatCommands.ArgumentsBase",
                "HNMO.GameLogic.PlugIns.ChatCommands.BaseArgs",
                "HNMO.GameLogic.PlugIns.ChatCommands.DerivedArgs",
            }));

        Assert.That(derivedProps, Is.Not.Null);
        var derivedPropsList = (System.Collections.IList)derivedProps!;
        Assert.That(derivedPropsList.Count, Is.EqualTo(4));

        dynamic prop0 = derivedPropsList[0]!;
        dynamic prop1 = derivedPropsList[1]!;
        dynamic prop2 = derivedPropsList[2]!;
        dynamic prop3 = derivedPropsList[3]!;

        Assert.That((string)prop0.Name, Is.EqualTo("Mode"));
        Assert.That((string)prop0.Argument.ShortName, Is.EqualTo("t"));
        Assert.That((bool)prop0.Argument.IsRequired, Is.True);
        Assert.That((IEnumerable<string>)prop0.ValidValues.ValidValues, Is.EquivalentTo(new[] { "on", "off" }));

        Assert.That((string)prop1.Name, Is.EqualTo("Count"));
        Assert.That((string)prop1.Argument.ShortName, Is.EqualTo("b"));
        Assert.That((bool)prop1.Argument.IsRequired, Is.False);
        Assert.That((object)prop1.Range.Minimum, Is.EqualTo(1));
        Assert.That((object)prop1.Range.Maximum, Is.EqualTo(10));

        Assert.That((string)prop2.Name, Is.EqualTo("ItemGroup"));
        Assert.That(prop2.ValueReference.Kind.ToString(), Is.EqualTo("Item"));
        Assert.That((string)prop2.ValueReference.GroupWith, Is.EqualTo("ItemNumber"));

        Assert.That((string)prop3.Name, Is.EqualTo("BaseNote"));

        var derivedType = loaded.Assembly.GetType("HNMO.GameLogic.PlugIns.ChatCommands.DerivedArgs", throwOnError: true)!;
        dynamic instance = Activator.CreateInstance(derivedType)!;
        for (var i = 0; i < 4; i++)
        {
            dynamic prop = derivedPropsList[i]!;
            Delegate setterDelegate = prop.SetValue;
            Assert.That(setterDelegate.Target, Is.Not.InstanceOf<PropertyInfo>());
        }

        prop1.SetValue(instance, 9);
        Assert.That((int)instance.Count, Is.EqualTo(9));
    }

    [Test]
    public void Sg008_ChatCommandArgumentsGenerator_PrivateSetterSkipsWholeClass()
    {
        const string snippet = """
            namespace HNMO.GameLogic.PlugIns.ChatCommands;

            public sealed class PrivateSetArgs : ArgumentsBase
            {
                public string Visible { get; set; } = string.Empty;

                public int Locked { get; private set; }
            }
            """;

        var compilation = RoslynCompilationHarness.CreateCompilation("HNMO.GameLogic", [ChatCommandSupportStubs, snippet]);
        var (runResult, outputCompilation, diagnostics) = RoslynCompilationHarness.RunGenerators(compilation, new ChatCommandArgumentsGenerator());

        Assert.That(diagnostics, Is.Empty);
        var code = runResult.Results[0].GeneratedSources[0].SourceText.ToString();
        Assert.That(code, Does.Not.Contain("PrivateSetArgs"));

        var peBytes = RoslynCompilationHarness.EmitToPeBytes(outputCompilation);
        using var loaded = RoslynCompilationHarness.LoadAssembly(peBytes);
        RuntimeHelpers.RunModuleConstructor(loaded.Assembly.Modules.First().ModuleHandle);

        var registryHost = loaded.Assembly.GetType("HNMO.GameLogic.PlugIns.ChatCommands.ChatCommandArguments", throwOnError: true)!;
        dynamic registrations = registryHost.GetProperty("Registrations", BindingFlags.Public | BindingFlags.Static)!.GetValue(null)!;
        var names = new List<string>();
        foreach (var entry in registrations)
        {
            names.Add(((Type)entry.Item1).FullName!);
        }

        Assert.That(names, Does.Not.Contain("HNMO.GameLogic.PlugIns.ChatCommands.PrivateSetArgs"));
    }

    [Test]
    public void Sg009_ChatCommandArgumentsGenerator_MissingMetadataTypesEmitsNothing()
    {
        const string snippet = "namespace HNMO.DataModel; public class UnrelatedEntity { public int Id { get; set; } }";
        var compilation = RoslynCompilationHarness.CreateCompilation("HNMO.DataModel", [snippet]);
        var (runResult, _, diagnostics) = RoslynCompilationHarness.RunGenerators(compilation, new ChatCommandArgumentsGenerator());

        Assert.That(diagnostics, Is.Empty);
        Assert.That(runResult.GeneratedTrees, Is.Empty);
    }

    [Test]
    public void Sg010_ChatCommandArgumentsGenerator_HyphenatedAssemblyNameUsesGlobalNamespace()
    {
        const string snippet = """
            namespace HNMO.GameLogic.PlugIns.ChatCommands;

            public sealed class SimpleArgs : ArgumentsBase
            {
                public int X { get; set; }
            }
            """;

        var compilation = RoslynCompilationHarness.CreateCompilation("HNMO-Dynamic-Test", [ChatCommandSupportStubs, snippet]);
        var (runResult, outputCompilation, diagnostics) = RoslynCompilationHarness.RunGenerators(compilation, new ChatCommandArgumentsGenerator());

        Assert.That(diagnostics, Is.Empty);
        var code = runResult.Results[0].GeneratedSources[0].SourceText.ToString();
        Assert.That(code, Does.Not.Contain("namespace HNMO-Dynamic-Test"));

        var peBytes = RoslynCompilationHarness.EmitToPeBytes(outputCompilation);
        using var loaded = RoslynCompilationHarness.LoadAssembly(peBytes);
        var globalType = loaded.Assembly.GetType("GeneratedChatCommandArguments", throwOnError: true);
        Assert.That(globalType, Is.Not.Null);
        Assert.That(globalType!.Namespace, Is.Null);
    }

    [Test]
    public void Sg011_DeadResourceGeneratorAndCaptionHelper_AreOmittedAndEmitZeroFiles()
    {
        var generatorAssembly = typeof(CloneableGenerator).Assembly;
        Assert.That(generatorAssembly.GetName().Name, Is.EqualTo("HNMO.SourceGenerators"));
        Assert.That(generatorAssembly.GetType("HNMO.SourceGenerators.ResourceGenerator"), Is.Null);
        Assert.That(generatorAssembly.GetType("HNMO.SourceGenerators.CaptionHelper"), Is.Null);

        const string snippet = """
            namespace HNMO.DataModel.Configuration;
            public class SampleModelType { public int Value { get; set; } }
            public enum AnyEnum { First, Second }
            """;

        var compilation = RoslynCompilationHarness.CreateCompilation("HNMO.DataModel", [snippet]);
        var (runResult, _, diagnostics) = RoslynCompilationHarness.RunGenerators(
            compilation,
            new CloneableGenerator(),
            new TypeNameFactoryGenerator(),
            new ChatCommandArgumentsGenerator());

        Assert.That(diagnostics, Is.Empty);
        Assert.That(runResult.GeneratedTrees, Is.Empty);
    }

    [Test]
    public void CloneableGenerator_IncrementalPipeline_CachesUnchangedModelSteps()
    {
        const string snippet = """
            namespace HNMO.DataModel.Configuration;
            using HNMO.Annotations;

            [Cloneable]
            public partial class CachedConfigItem
            {
                public int Level { get; set; }
            }
            """;

        var parseOptions = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview);
        var initialCompilation = RoslynCompilationHarness.CreateCompilation("HNMO.DataModel", [DataModelCloneSupportStubs, snippet]);
        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            generators: [new CloneableGenerator().AsSourceGenerator()],
            parseOptions: parseOptions,
            driverOptions: new GeneratorDriverOptions(IncrementalGeneratorOutputKind.None, trackIncrementalGeneratorSteps: true));

        driver = driver.RunGenerators(initialCompilation);
        var secondCompilation = initialCompilation.AddSyntaxTrees(
            CSharpSyntaxTree.ParseText("namespace Unrelated; public sealed class Extra { }", parseOptions, path: "Extra.cs"));
        driver = driver.RunGenerators(secondCompilation);

        var secondResult = driver.GetRunResult().Results[0];
        var outputSteps = secondResult.TrackedOutputSteps.Values.SelectMany(x => x).SelectMany(x => x.Outputs).ToList();
        Assert.That(outputSteps, Is.Not.Empty);
        Assert.That(outputSteps.All(o => o.Reason == IncrementalStepRunReason.Cached || o.Reason == IncrementalStepRunReason.Unchanged), Is.True);
    }

    private static void AssertAttributeShape(Type attributeType, AttributeTargets expectedTarget, bool inherited, bool allowMultiple)
    {
        Assert.That(attributeType.IsSealed, Is.True);
        Assert.That(attributeType.BaseType, Is.EqualTo(typeof(Attribute)));

        var usage = attributeType.GetCustomAttribute<AttributeUsageAttribute>();
        Assert.That(usage, Is.Not.Null);
        Assert.That(usage!.ValidOn, Is.EqualTo(expectedTarget));
        Assert.That(usage.Inherited, Is.EqualTo(inherited));
        Assert.That(usage.AllowMultiple, Is.EqualTo(allowMultiple));

        var ctors = attributeType.GetConstructors(BindingFlags.Public | BindingFlags.Instance);
        Assert.That(ctors, Has.Length.EqualTo(1));
        Assert.That(ctors[0].GetParameters(), Is.Empty);
    }
}

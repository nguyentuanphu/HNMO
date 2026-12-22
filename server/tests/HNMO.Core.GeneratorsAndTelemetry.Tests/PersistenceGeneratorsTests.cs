// <copyright file="PersistenceGeneratorsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.GeneratorsAndTelemetry.Tests;

using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using HNMO.Persistence.Generators;
using Microsoft.CodeAnalysis;
using NUnit.Framework;

/// <summary>
/// Verification tests for <c>HNMO.Persistence.Generators</c> covering vectors <c>PSG-001</c> through <c>PSG-006</c>
/// plus runtime reference-resolving converter and <c>OQ-2</c> classification checks.
/// </summary>
[TestFixture]
public sealed class PersistenceGeneratorsTests
{
    private const string PersistenceRegistryStubs = """
        namespace HNMO.Persistence;

        using System;
        using System.Collections.Generic;

        [AttributeUsage(AttributeTargets.Assembly, AllowMultiple = true)]
        public sealed class GeneratePersistentTypeRegistryAttribute : Attribute
        {
            public GeneratePersistentTypeRegistryAttribute(string targetNamespace)
            {
                this.TargetNamespace = targetNamespace;
            }

            public string TargetNamespace { get; }
        }

        [AttributeUsage(AttributeTargets.Assembly)]
        public sealed class PersistentTypeRegistryAttribute : Attribute
        {
            public PersistentTypeRegistryAttribute(Type registryType)
            {
                this.RegistryType = registryType;
            }

            public Type RegistryType { get; }
        }

        public abstract class PersistentType
        {
            protected PersistentType(Type type, bool hasFactory)
            {
                this.Type = type;
                this.HasFactory = hasFactory;
            }

            public Type Type { get; }

            public bool HasFactory { get; }

            public abstract object? CreateInstance();
        }

        public sealed class PersistentType<T> : PersistentType
            where T : class
        {
            private readonly Func<T>? _factory;

            public PersistentType(Func<T>? factory)
                : base(typeof(T), factory is not null)
            {
                this._factory = factory;
            }

            public override object? CreateInstance() => this._factory?.Invoke();
        }

        public interface IPersistentTypeRegistry
        {
            IReadOnlyList<PersistentType> Types { get; }
        }
        """;

    private const string ReferenceConverterRuntimeStubs = """
        namespace HNMO.Persistence
        {
            using System;

            public interface IIdentifiable
            {
                Guid Id { get; set; }
            }
        }

        namespace HNMO.Persistence.Json
        {
            using System;
            using System.Collections.Generic;
            using System.Text.Json;
            using System.Text.Json.Serialization;

            public sealed record ReferenceResolvingProperty(string JsonName, Type ValueType, bool IsCollection);

            public abstract class ReferenceResolvingConverterBase<T> : JsonConverter<T>
                where T : class, HNMO.Persistence.IIdentifiable, new()
            {
                private readonly Dictionary<string, (int Index, ReferenceResolvingProperty Prop)> _lookup;
                private readonly HashSet<Type> _ignoredTypes;

                protected ReferenceResolvingConverterBase(ReferenceResolvingProperty[] properties, Type[] ignoredTypes)
                {
                    this.Properties = properties;
                    this._ignoredTypes = new HashSet<Type>(ignoredTypes ?? Array.Empty<Type>());
                    this._lookup = new Dictionary<string, (int, ReferenceResolvingProperty)>(StringComparer.InvariantCultureIgnoreCase);
                    for (var i = 0; i < properties.Length; i++)
                    {
                        this._lookup[properties[i].JsonName] = (i, properties[i]);
                    }
                }

                public IReadOnlyList<ReferenceResolvingProperty> Properties { get; }

                public override T? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
                {
                    if (reader.TokenType == JsonTokenType.Null)
                    {
                        return null;
                    }

                    if (reader.TokenType != JsonTokenType.StartObject)
                    {
                        throw new JsonException("Expected StartObject.");
                    }

                    var instance = new T();
                    while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
                    {
                        var propName = reader.GetString()!;
                        reader.Read();
                        if (!this._lookup.TryGetValue(propName, out var entry) || this._ignoredTypes.Contains(entry.Prop.ValueType))
                        {
                            reader.Skip();
                            continue;
                        }

                        if (!entry.Prop.IsCollection)
                        {
                            this.ReadPropertyValue(entry.Index, ref reader, instance, options);
                        }
                        else if (reader.TokenType == JsonTokenType.StartArray)
                        {
                            while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
                            {
                                this.ReadCollectionItem(entry.Index, ref reader, instance, options);
                            }
                        }
                        else
                        {
                            reader.Skip();
                        }
                    }

                    return instance;
                }

                public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options)
                {
                    throw new NotSupportedException();
                }

                public void InvokeOutOfRangeProperty(int badIndex, T target, JsonSerializerOptions options)
                {
                    var dummyReader = new Utf8JsonReader("{}"u8);
                    this.ReadPropertyValue(badIndex, ref dummyReader, target, options);
                }

                public void InvokeOutOfRangeCollection(int badIndex, T target, JsonSerializerOptions options)
                {
                    var dummyReader = new Utf8JsonReader("[]"u8);
                    this.ReadCollectionItem(badIndex, ref dummyReader, target, options);
                }

                protected TValue? ReadValue<TValue>(ref Utf8JsonReader reader, JsonSerializerOptions options)
                {
                    if (reader.TokenType == JsonTokenType.Null)
                    {
                        return default;
                    }

                    return JsonSerializer.Deserialize<TValue>(ref reader, options);
                }

                protected abstract void ReadPropertyValue(int index, ref Utf8JsonReader reader, T target, JsonSerializerOptions options);

                protected abstract void ReadCollectionItem(int index, ref Utf8JsonReader reader, T target, JsonSerializerOptions options);
            }

            public static class ReferenceResolvingTypeInfoResolver
            {
                public static List<(Type RegisteredType, Func<JsonSerializerOptions, JsonConverter>? Factory)> Entries { get; } = new();

                public static void Register<T>(Func<JsonSerializerOptions, JsonConverter>? converterFactory)
                {
                    Entries.Add((typeof(T), converterFactory));
                }
            }

            public static class ReferenceResolvingConverterRegistry
            {
                public static Dictionary<Type, Func<Type[], JsonConverter>> Factories { get; } = new();

                public static void Register<T>(Func<Type[], JsonConverter<T>> factory)
                    where T : class
                {
                    Factories[typeof(T)] = ignored => factory(ignored);
                }
            }
        }
        """;

    [Test]
    public void Psg001_PersistentTypeRegistryGenerator_ExactNamespaceFilterAndFactory()
    {
        const string snippet = """
            [assembly: HNMO.Persistence.GeneratePersistentTypeRegistry("HNMO.Persistence.BasicModel")]

            namespace HNMO.Persistence.BasicModel
            {
                public class Alpha
                {
                }

                public abstract class AbstractBeta
                {
                }

                public class GammaNoDefaultCtor
                {
                    public GammaNoDefaultCtor(int x)
                    {
                    }
                }

                public static class IgnoredStatic
                {
                }

                public class IgnoredGeneric<T>
                {
                }

                public class Outer
                {
                    public class IgnoredNested
                    {
                    }
                }
            }

            namespace HNMO.Persistence.BasicModel.Sub
            {
                public class IgnoredSubNamespace
                {
                }
            }
            """;

        var compilation = RoslynCompilationHarness.CreateCompilation("HNMO.Persistence", [PersistenceRegistryStubs, snippet]);
        var (runResult, outputCompilation, diagnostics) = RoslynCompilationHarness.RunGenerators(compilation, new PersistentTypeRegistryGenerator());

        Assert.That(diagnostics, Is.Empty);
        Assert.That(runResult.Results[0].GeneratedSources, Has.Length.EqualTo(1));

        var generated = runResult.Results[0].GeneratedSources[0];
        Assert.That(generated.HintName, Is.EqualTo("GeneratedPersistentTypeRegistry.g.cs"));
        Assert.That(
            generated.SourceText.ToString(),
            Does.Contain("[assembly: global::HNMO.Persistence.PersistentTypeRegistry(typeof(global::HNMO.Persistence.GeneratedPersistentTypeRegistry))]"));

        var peBytes = RoslynCompilationHarness.EmitToPeBytes(outputCompilation);
        using var loaded = RoslynCompilationHarness.LoadAssembly(peBytes);

        var attrType = loaded.Assembly.GetType("HNMO.Persistence.PersistentTypeRegistryAttribute", throwOnError: true)!;
        dynamic? asmAttr = loaded.Assembly.GetCustomAttribute(attrType);
        Assert.That(asmAttr, Is.Not.Null);

        Type registryType = asmAttr!.RegistryType;
        Assert.That(registryType.FullName, Is.EqualTo("HNMO.Persistence.GeneratedPersistentTypeRegistry"));

        object registry = Activator.CreateInstance(registryType)!;
        var typesEnumerable = (System.Collections.IEnumerable)registryType.GetProperty("Types")!.GetValue(registry)!;
        var results = new List<(string Name, bool HasFactory, bool CreatedNonNull)>();
        foreach (var entry in typesEnumerable)
        {
            var entryType = entry.GetType();
            var entityType = (Type)entryType.GetProperty("Type")!.GetValue(entry)!;
            var hasFactory = (bool)entryType.GetProperty("HasFactory")!.GetValue(entry)!;
            object? instance = entryType.GetMethod("CreateInstance")!.Invoke(entry, null);
            results.Add((entityType.FullName!, hasFactory, instance is not null));
        }

        Assert.That(
            results,
            Is.EqualTo(new[]
            {
                ("HNMO.Persistence.BasicModel.Alpha", true, true),
                ("HNMO.Persistence.BasicModel.AbstractBeta", false, false),
                ("HNMO.Persistence.BasicModel.GammaNoDefaultCtor", false, false),
                ("HNMO.Persistence.BasicModel.Outer", true, true),
            }));
    }

    [Test]
    public void Psg002_PersistentTypeRegistryGenerator_EmptyTargetNamespaceStillEmitsEmptyRegistry()
    {
        const string snippet = """
            [assembly: HNMO.Persistence.GeneratePersistentTypeRegistry("HNMO.Persistence.EmptyModel")]

            namespace Other
            {
                public class Something
                {
                }
            }
            """;

        var compilation = RoslynCompilationHarness.CreateCompilation("HNMO.Persistence", [PersistenceRegistryStubs, snippet]);
        var (runResult, outputCompilation, diagnostics) = RoslynCompilationHarness.RunGenerators(compilation, new PersistentTypeRegistryGenerator());

        Assert.That(diagnostics, Is.Empty);
        Assert.That(runResult.Results[0].GeneratedSources, Has.Length.EqualTo(1));

        var peBytes = RoslynCompilationHarness.EmitToPeBytes(outputCompilation);
        using var loaded = RoslynCompilationHarness.LoadAssembly(peBytes);
        var registryType = loaded.Assembly.GetType("HNMO.Persistence.GeneratedPersistentTypeRegistry", throwOnError: true)!;
        object registry = Activator.CreateInstance(registryType)!;
        var typesCollection = (System.Collections.ICollection)registryType.GetProperty("Types")!.GetValue(registry)!;
        Assert.That(typesCollection.Count, Is.EqualTo(0));
    }

    [Test]
    public void Psg003_ReferenceResolvingConverterGenerator_FourPropertyHandlerKindsAndRuntimeDeserialization()
    {
        const string snippet = """
            namespace HNMO.Persistence.EntityFramework.Model;
            using System;
            using System.Collections.Generic;
            using System.Text.Json.Serialization;
            using HNMO.Persistence;

            public class BaseSkill
            {
                public int Power { get; set; }
            }

            public class Skill : BaseSkill, IIdentifiable
            {
                public Guid Id { get; set; }

                public override bool Equals(object? obj) => obj is Skill other && other.Id == this.Id;

                public override int GetHashCode() => this.Id.GetHashCode();
            }

            public class OwnerSkillJoin
            {
                public Guid OwnerId { get; set; }

                public Guid SkillId { get; set; }

                public Skill Skill { get; set; } = null!;
            }

            public class Child : IIdentifiable
            {
                public Guid Id { get; set; }

                public override bool Equals(object? obj) => obj is Child other && other.Id == this.Id;

                public override int GetHashCode() => this.Id.GetHashCode();
            }

            public class Owner : IIdentifiable
            {
                public Guid Id { get; set; }

                public int Level { get; set; } = 99;

                public string? Title { get; set; } = "DefaultTitle";

                [JsonPropertyName("rawChildren")]
                public ICollection<Child> RawChildren { get; } = new List<Child>();

                [JsonIgnore]
                public ICollection<Child> Children => this.RawChildren;

                public ICollection<BaseSkill> Skills { get; set; } = new List<BaseSkill>();

                public ICollection<OwnerSkillJoin> JoinedSkills { get; } = new List<OwnerSkillJoin>();

                public ICollection<int> PlainTags { get; } = new List<int>();
            }
            """;

        var compilation = RoslynCompilationHarness.CreateCompilation(
            "HNMO.Persistence.EntityFramework",
            [ReferenceConverterRuntimeStubs, snippet]);
        var (runResult, outputCompilation, diagnostics) = RoslynCompilationHarness.RunGenerators(
            compilation,
            new ReferenceResolvingConverterGenerator());

        Assert.That(diagnostics, Is.Empty);
        var sources = runResult.Results[0].GeneratedSources;
        var ownerSource = sources.Single(s => s.HintName == "HNMO.Persistence.EntityFramework.Model.Owner.ReferenceResolvingConverter.g.cs");
        Assert.That(ownerSource.SourceText.ToString(), Does.Contain("#nullable disable"));

        var peBytes = RoslynCompilationHarness.EmitToPeBytes(outputCompilation);
        using var loaded = RoslynCompilationHarness.LoadAssembly(peBytes);
        RuntimeHelpers.RunModuleConstructor(loaded.Assembly.Modules.First().ModuleHandle);

        var ownerConverterType = loaded.Assembly.GetType(
            "HNMO.Persistence.EntityFramework.Model.OwnerReferenceResolvingConverter",
            throwOnError: true)!;
        Assert.That(ownerConverterType.IsGenericType, Is.False);

        dynamic converter = Activator.CreateInstance(ownerConverterType, [Type.EmptyTypes])!;
        var propSnapshot = new List<(string JsonName, string ValueType, bool IsCollection)>();
        foreach (var p in converter.Properties)
        {
            propSnapshot.Add(((string)p.JsonName, ((Type)p.ValueType).FullName!, (bool)p.IsCollection));
        }

        Assert.That(
            propSnapshot,
            Is.EqualTo(new[]
            {
                ("Id", "System.Guid", false),
                ("Level", "System.Int32", false),
                ("Title", "System.String", false),
                ("rawChildren", "HNMO.Persistence.EntityFramework.Model.Child", true),
                ("Skills", "HNMO.Persistence.EntityFramework.Model.Skill", true),
                ("PlainTags", "System.Int32", true),
            }));

        // Verify runtime deserialization including null-handling and Contains deduplication rules:
        var registryType = loaded.Assembly.GetType("HNMO.Persistence.Json.ReferenceResolvingConverterRegistry", throwOnError: true)!;
        dynamic factories = registryType.GetProperty("Factories")!.GetValue(null)!;
        var options = new JsonSerializerOptions
        {
            TypeInfoResolver = new System.Text.Json.Serialization.Metadata.DefaultJsonTypeInfoResolver(),
        };
        foreach (var kvp in factories)
        {
            Func<Type[], JsonConverter> factory = kvp.Value;
            options.Converters.Add(factory(Type.EmptyTypes));
        }

        var ownerType = loaded.Assembly.GetType("HNMO.Persistence.EntityFramework.Model.Owner", throwOnError: true)!;
        const string jsonPayload = """
            {
              "Id": "11111111-1111-1111-1111-111111111111",
              "Level": null,
              "Title": null,
              "rawChildren": [
                { "Id": "22222222-2222-2222-2222-222222222222" },
                { "Id": "22222222-2222-2222-2222-222222222222" }
              ],
              "Skills": [
                { "Id": "33333333-3333-3333-3333-333333333333", "Power": 50 },
                { "Id": "33333333-3333-3333-3333-333333333333", "Power": 50 }
              ],
              "PlainTags": [7, 7, 9]
            }
            """;

        dynamic deserialized = JsonSerializer.Deserialize(jsonPayload, ownerType, options)!;
        Assert.That((Guid)deserialized.Id, Is.EqualTo(Guid.Parse("11111111-1111-1111-1111-111111111111")));
        Assert.That((int)deserialized.Level, Is.EqualTo(0));
        Assert.That((string?)deserialized.Title, Is.EqualTo("DefaultTitle"));
        Assert.That((int)deserialized.RawChildren.Count, Is.EqualTo(1));
        Assert.That((int)deserialized.Skills.Count, Is.EqualTo(1));
        Assert.That((IEnumerable<int>)deserialized.PlainTags, Is.EqualTo(new[] { 7, 7, 9 }));

        Assert.Throws<ArgumentOutOfRangeException>(() => converter.InvokeOutOfRangeProperty(99, deserialized, options));
        Assert.Throws<ArgumentOutOfRangeException>(() => converter.InvokeOutOfRangeCollection(99, deserialized, options));
    }

    [Test]
    public void Psg004_ReferenceResolvingConverterGenerator_UnsafeAccessorForProtectedSetterAcrossAssemblies()
    {
        const string baseAssemblySource = """
            namespace HNMO.DataModel;

            public class BaseEntity
            {
                public int ProtectedCode { get; protected set; }
            }
            """;

        var baseCompilation = RoslynCompilationHarness.CreateCompilation("HNMO.DataModel", [baseAssemblySource]);
        var basePeBytes = RoslynCompilationHarness.EmitToPeBytes(baseCompilation);
        var baseMetadataRef = MetadataReference.CreateFromImage(basePeBytes);

        const string modelAssemblySource = """
            namespace HNMO.Persistence.BasicModel;
            using System;
            using HNMO.Persistence;

            public class DerivedEntity : HNMO.DataModel.BaseEntity, IIdentifiable
            {
                public Guid Id { get; set; }
            }
            """;

        var modelCompilation = RoslynCompilationHarness.CreateCompilation(
            "HNMO.Persistence.BasicModel",
            [ReferenceConverterRuntimeStubs, modelAssemblySource],
            extraReferences: [baseMetadataRef]);

        var (runResult, outputCompilation, diagnostics) = RoslynCompilationHarness.RunGenerators(
            modelCompilation,
            new ReferenceResolvingConverterGenerator());

        Assert.That(diagnostics, Is.Empty);
        var converterSource = runResult.Results[0].GeneratedSources
            .Single(s => s.HintName == "HNMO.Persistence.BasicModel.DerivedEntity.ReferenceResolvingConverter.g.cs")
            .SourceText.ToString();

        Assert.That(
            converterSource,
            Does.Contain("[global::System.Runtime.CompilerServices.UnsafeAccessor(global::System.Runtime.CompilerServices.UnsafeAccessorKind.Method, Name = \"set_ProtectedCode\")]"));
        Assert.That(converterSource, Does.Contain("(global::HNMO.DataModel.BaseEntity instance, int value)"));

        var modelPeBytes = RoslynCompilationHarness.EmitToPeBytes(outputCompilation);
        using var loaded = RoslynCompilationHarness.LoadAssembly(modelPeBytes, ("HNMO.DataModel", basePeBytes));
        RuntimeHelpers.RunModuleConstructor(loaded.Assembly.Modules.First().ModuleHandle);

        var derivedType = loaded.Assembly.GetType("HNMO.Persistence.BasicModel.DerivedEntity", throwOnError: true)!;
        var converterType = loaded.Assembly.GetType(
            "HNMO.Persistence.BasicModel.DerivedEntityReferenceResolvingConverter",
            throwOnError: true)!;

        var converter = (JsonConverter)Activator.CreateInstance(converterType, [Type.EmptyTypes])!;
        var options = new JsonSerializerOptions
        {
            TypeInfoResolver = new System.Text.Json.Serialization.Metadata.DefaultJsonTypeInfoResolver(),
        };
        options.Converters.Add(converter);

        dynamic instance = JsonSerializer.Deserialize("{\"ProtectedCode\": 777}", derivedType, options)!;
        Assert.That((int)instance.ProtectedCode, Is.EqualTo(777));
    }

    [Test]
    public void Psg005_ReferenceResolvingConverterGenerator_TypeInfoResolverBuiltInConverters()
    {
        const string snippet = """
            namespace HNMO.Sample
            {
                public enum SampleEnum
                {
                    Zero = 0,
                    One = 1,
                }
            }

            namespace HNMO.Persistence.BasicModel
            {
                using System;
                using HNMO.Persistence;
                using HNMO.Sample;

                public class OtherEntity : IIdentifiable
                {
                    public Guid Id { get; set; }
                }

                public class CarrierEntity : IIdentifiable
                {
                    public Guid Id { get; set; }

                    public int? OptionalCount { get; set; }

                    public byte[] Payload { get; set; } = Array.Empty<byte>();

                    public string Label { get; set; } = string.Empty;

                    public SampleEnum Mode { get; set; }

                    public OtherEntity? Linked { get; set; }
                }
            }
            """;

        var compilation = RoslynCompilationHarness.CreateCompilation(
            "HNMO.Persistence",
            [ReferenceConverterRuntimeStubs, snippet]);
        var (runResult, outputCompilation, diagnostics) = RoslynCompilationHarness.RunGenerators(
            compilation,
            new ReferenceResolvingConverterGenerator());

        Assert.That(diagnostics, Is.Empty);
        var bootstrap = runResult.Results[0].GeneratedSources
            .Single(s => s.HintName == "GeneratedReferenceResolvingConverters.g.cs")
            .SourceText.ToString();

        Assert.That(bootstrap, Does.Contain("ReferenceResolvingTypeInfoResolver.Register<global::HNMO.Persistence.BasicModel.OtherEntity>(null);"));
        Assert.That(bootstrap, Does.Contain("JsonMetadataServices.GetEnumConverter<global::HNMO.Sample.SampleEnum>(options)"));
        Assert.That(bootstrap, Does.Contain("JsonMetadataServices.ByteArrayConverter"));
        Assert.That(bootstrap, Does.Contain("JsonMetadataServices.GuidConverter"));
        Assert.That(bootstrap, Does.Contain("JsonMetadataServices.Int32Converter"));
        Assert.That(bootstrap, Does.Contain("JsonMetadataServices.GetNullableConverter<int>(options)"));
        Assert.That(bootstrap, Does.Contain("JsonMetadataServices.StringConverter"));

        var peBytes = RoslynCompilationHarness.EmitToPeBytes(outputCompilation);
        using var loaded = RoslynCompilationHarness.LoadAssembly(peBytes);
        RuntimeHelpers.RunModuleConstructor(loaded.Assembly.Modules.First().ModuleHandle);

        var resolverType = loaded.Assembly.GetType("HNMO.Persistence.Json.ReferenceResolvingTypeInfoResolver", throwOnError: true)!;
        dynamic entries = resolverType.GetProperty("Entries")!.GetValue(null)!;

        var options = new JsonSerializerOptions
        {
            TypeInfoResolver = new System.Text.Json.Serialization.Metadata.DefaultJsonTypeInfoResolver(),
        };
        var map = new Dictionary<string, bool>(StringComparer.Ordinal);
        foreach (var entry in entries)
        {
            Type regType = entry.Item1;
            Delegate? factory = entry.Item2;
            if (factory is not null)
            {
                var converter = factory.DynamicInvoke(options);
                Assert.That(converter, Is.Not.Null);
            }

            map[regType.ToString()] = factory is not null;
        }

        Assert.That(map["HNMO.Persistence.BasicModel.OtherEntity"], Is.False);
        Assert.That(map["HNMO.Persistence.BasicModel.CarrierEntity"], Is.False);
        Assert.That(map["HNMO.Sample.SampleEnum"], Is.True);
        Assert.That(map["System.Byte[]"], Is.True);
        Assert.That(map["System.Guid"], Is.True);
        Assert.That(map["System.Int32"], Is.True);
        Assert.That(map["System.Nullable`1[System.Int32]"], Is.True);
        Assert.That(map["System.String"], Is.True);
    }

    [Test]
    public void Psg006_ReferenceResolvingConverterGenerator_NonHnmoNamespaceOrMissingDefaultCtorSkipped()
    {
        const string snippet = """
            namespace CustomVendor.Model
            {
                public class ExternalEntity : HNMO.Persistence.IIdentifiable
                {
                    public System.Guid Id { get; set; }
                }
            }

            namespace HNMO.Persistence.BasicModel
            {
                public class NoDefaultCtor : HNMO.Persistence.IIdentifiable
                {
                    public NoDefaultCtor(int x)
                    {
                    }

                    public System.Guid Id { get; set; }
                }
            }
            """;

        var compilation = RoslynCompilationHarness.CreateCompilation(
            "HNMO.Persistence",
            [ReferenceConverterRuntimeStubs, snippet]);
        var (runResult, _, diagnostics) = RoslynCompilationHarness.RunGenerators(
            compilation,
            new ReferenceResolvingConverterGenerator());

        Assert.That(diagnostics, Is.Empty);
        Assert.That(runResult.GeneratedTrees, Is.Empty);
    }

    [Test]
    public void Psg007_Oq2_PersistenceCliSourceGenerator_IsDeferredToWave5AlongsideDataModel()
    {
        // Per SPEC.md §9 OQ-2, HNMO.Persistence.SourceGenerator (BasicModelGenerator G8 & EfCoreModelGenerator G9)
        // reflects over HNMO.DataModel at PreBuild time and is scheduled for Wave 5 alongside DataModel + Persistence.
        // Verify HNMO.Persistence.Generators ships strictly the two pure in-memory Roslyn analyzers (G6 & G7).
        var persistenceGenAssembly = typeof(PersistentTypeRegistryGenerator).Assembly;
        Assert.That(persistenceGenAssembly.GetName().Name, Is.EqualTo("HNMO.Persistence.Generators"));

        var exportedGenerators = persistenceGenAssembly
            .GetExportedTypes()
            .Where(t => typeof(IIncrementalGenerator).IsAssignableFrom(t))
            .Select(t => t.Name)
            .OrderBy(n => n, StringComparer.Ordinal)
            .ToArray();

        Assert.That(
            exportedGenerators,
            Is.EqualTo(new[]
            {
                nameof(PersistentTypeRegistryGenerator),
                nameof(ReferenceResolvingConverterGenerator),
            }));
    }
}

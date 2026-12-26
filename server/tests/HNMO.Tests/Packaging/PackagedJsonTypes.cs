// <copyright file="PackagedJsonTypes.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests.Packaging;

using System.Collections.Immutable;
using System.IO;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Text.RegularExpressions;
using System.Xml.Linq;

/// <summary>
/// Finds the types which the code of the modules writes or reads as JSON, and which of them lose their names in the package.
/// </summary>
internal sealed class PackagedJsonTypes : IDisposable
{
    private static readonly HashSet<string> JsonClasses = new(StringComparer.Ordinal)
    {
        "JsonSerializer", "HttpContentJsonExtensions", "HttpClientJsonExtensions", "JsonContent", "HttpResponseJsonExtensions",
        "HttpRequestJsonExtensions", "Results", "TypedResults", "JsonValue",
    };

    private readonly List<Module> _modules = [];

    private readonly HashSet<string> _helpers = new(StringComparer.Ordinal);

    /// <summary>Initializes a new instance of the <see cref="PackagedJsonTypes"/> class.</summary>
    /// <param name="template">The path of the settings of the obfuscator.</param>
    /// <param name="directory">The directory of the assemblies.</param>
    public PackagedJsonTypes(string template, string directory)
    {
        foreach (var element in XDocument.Load(template).Descendants("Module"))
        {
            var path = Path.Combine(directory, Path.GetFileName(element.Attribute("file")!.Value));
            if (File.Exists(path))
            {
                this._modules.Add(new Module(path, element));
            }
            else
            {
                this.MissingModules.Add(Path.GetFileName(path));
            }
        }
    }

    /// <summary>Gets the names of the modules which aren't in the directory.</summary>
    public List<string> MissingModules { get; } = [];

    /// <summary>Gets the number of types which are written or read as JSON.</summary>
    public int CheckedTypes { get; private set; }

    /// <inheritdoc/>
    public void Dispose() => this._modules.ForEach(module => module.Dispose());

    /// <summary>Finds the types which are written or read as JSON, but whose names the package removes.</summary>
    /// <returns>The names of the types with the place of their use.</returns>
    public IReadOnlyList<string> FindRenamedTypes()
    {
        // A generic method which hands its type parameter on to the serializer is a serializer itself, also over several steps.
        int known;
        do
        {
            known = this._helpers.Count;
            this._modules.ForEach(this.FindHelpers);
        }
        while (known != this._helpers.Count);

        var found = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var module in this._modules)
        {
            foreach (var (type, usedBy) in this.GetJsonTypes(module))
            {
                this.CheckedTypes++;
                if (!module.KeepsNames(type))
                {
                    found.TryAdd($"{module.Name}: {module.NameOf(type)}", usedBy);
                }
            }
        }

        return found.Select(pair => $"{pair.Key} ({pair.Value})").ToList();
    }

    private void FindHelpers(Module module)
    {
        var reader = module.Reader;
        foreach (var handle in reader.MethodDefinitions)
        {
            var method = reader.GetMethodDefinition(handle);
            foreach (var spec in module.CalledSpecifications(method))
            {
                var specification = reader.GetMethodSpecification(spec);
                if (!this.IsJson(module, specification.Method))
                {
                    continue;
                }

                var arguments = specification.DecodeSignature(TypeNames.Instance, null);
                if (arguments.Any(argument => argument.HasMethodParameter))
                {
                    this._helpers.Add(module.MemberKey(module.OwnerOf(handle)));
                }

                if (arguments.Any(argument => argument.HasTypeParameter))
                {
                    this._helpers.Add("class " + module.ClassKey(method.GetDeclaringType()));
                }
            }
        }
    }

    private bool IsJson(Module module, EntityHandle method)
    {
        var (type, name) = module.Describe(method);
        return (JsonClasses.Contains(type.Split('.', '/')[^1]) && type.StartsWith("System.", StringComparison.Ordinal) | type.StartsWith("Microsoft.", StringComparison.Ordinal))
            || this._helpers.Contains($"{type}::{name}");
    }

    private Dictionary<TypeDefinitionHandle, string> GetJsonTypes(Module module)
    {
        var reader = module.Reader;
        var result = new Dictionary<TypeDefinitionHandle, string>();
        var open = new Stack<(TypeDefinitionHandle Type, string UsedBy)>();
        foreach (var handle in reader.MethodDefinitions)
        {
            var method = reader.GetMethodDefinition(handle);
            foreach (var spec in module.CalledSpecifications(method))
            {
                var specification = reader.GetMethodSpecification(spec);
                if (this.IsJson(module, specification.Method))
                {
                    var usedBy = module.MemberKey(module.OwnerOf(handle));
                    foreach (var type in specification.DecodeSignature(TypeNames.Instance, null).SelectMany(argument => argument.Types))
                    {
                        open.Push((type, usedBy));
                    }
                }
            }
        }

        for (var row = 1; row <= reader.GetTableRowCount(TableIndex.TypeSpec); row++)
        {
            var signature = reader.GetTypeSpecification(MetadataTokens.TypeSpecificationHandle(row)).DecodeSignature(TypeNames.Instance, null);
            if (signature.Generic is { } generic && this._helpers.Contains("class " + generic))
            {
                foreach (var type in signature.Arguments)
                {
                    open.Push((type, generic));
                }
            }
        }

        while (open.TryPop(out var next))
        {
            if (!result.TryAdd(next.Type, next.UsedBy))
            {
                continue;
            }

            var definition = reader.GetTypeDefinition(next.Type);
            foreach (var property in module.JsonProperties(definition))
            {
                foreach (var type in property.DecodeSignature(TypeNames.Instance, null).ReturnType.Types)
                {
                    open.Push((type, module.NameOf(next.Type)));
                }
            }

            if (definition.BaseType.Kind == HandleKind.TypeDefinition)
            {
                open.Push(((TypeDefinitionHandle)definition.BaseType, module.NameOf(next.Type)));
            }
        }

        // The names of an enumeration's values only matter where they are written as text; the number is the usual way.
        foreach (var type in result.Keys.Where(module.IsNumber).ToList())
        {
            result.Remove(type);
        }

        return result;
    }

    /// <summary>A type of a signature: the types of the own module in it, and whether it holds type parameters.</summary>
    /// <param name="Types">The types of the module.</param>
    /// <param name="HasMethodParameter">Whether it holds a type parameter of the method.</param>
    /// <param name="HasTypeParameter">Whether it holds a type parameter of the class.</param>
    /// <param name="Generic">The name of the generic class, if it is one.</param>
    /// <param name="Arguments">The types of the module in the arguments of the generic class.</param>
    /// <param name="Name">The name.</param>
    private sealed record Signature(ImmutableArray<TypeDefinitionHandle> Types, bool HasMethodParameter = false, bool HasTypeParameter = false, string? Generic = null, ImmutableArray<TypeDefinitionHandle> Arguments = default, string Name = "")
    {
        public static readonly Signature Other = new([]);
    }

    private sealed class TypeNames : ISignatureTypeProvider<Signature, object?>
    {
        public static readonly TypeNames Instance = new();

        public Signature GetArrayType(Signature elementType, ArrayShape shape) => elementType;

        public Signature GetByReferenceType(Signature elementType) => elementType;

        public Signature GetFunctionPointerType(MethodSignature<Signature> signature) => Signature.Other;

        public Signature GetGenericInstantiation(Signature genericType, ImmutableArray<Signature> typeArguments)
        {
            var arguments = typeArguments.SelectMany(argument => argument.Types).ToImmutableArray();
            return new([.. genericType.Types, .. arguments], typeArguments.Any(a => a.HasMethodParameter), typeArguments.Any(a => a.HasTypeParameter), genericType.Name, arguments);
        }

        public Signature GetGenericMethodParameter(object? genericContext, int index) => new([], HasMethodParameter: true);

        public Signature GetGenericTypeParameter(object? genericContext, int index) => new([], HasTypeParameter: true);

        public Signature GetModifiedType(Signature modifier, Signature unmodifiedType, bool isRequired) => unmodifiedType;

        public Signature GetPinnedType(Signature elementType) => elementType;

        public Signature GetPointerType(Signature elementType) => elementType;

        public Signature GetPrimitiveType(PrimitiveTypeCode typeCode) => Signature.Other;

        public Signature GetSZArrayType(Signature elementType) => elementType;

        public Signature GetTypeFromDefinition(MetadataReader reader, TypeDefinitionHandle handle, byte rawTypeKind) => new([handle], Name: Module.NameOf(reader, handle));

        public Signature GetTypeFromReference(MetadataReader reader, TypeReferenceHandle handle, byte rawTypeKind) => new([], Name: Module.NameOf(reader, handle));

        public Signature GetTypeFromSpecification(MetadataReader reader, object? genericContext, TypeSpecificationHandle handle, byte rawTypeKind)
            => reader.GetTypeSpecification(handle).DecodeSignature(this, genericContext);
    }

    private sealed class Module : IDisposable
    {
        private readonly PEReader _file;

        private readonly List<Regex> _keptNamespaces;

        private readonly List<Regex> _keptTypes;

        public Module(string path, XElement settings)
        {
            this.Name = Path.GetFileName(path);
            this._file = new PEReader(File.OpenRead(path));
            this.Reader = this._file.GetMetadataReader();
            this._keptNamespaces = settings.Elements("SkipNamespace").Select(element => ToPattern(element.Attribute("name")!.Value)).ToList();
            this._keptTypes = settings.Elements("SkipType")
                .Where(element => element.Attribute("skipMethods")?.Value == "true" && element.Attribute("skipProperties")?.Value == "true")
                .Select(element => ToPattern(element.Attribute("name")!.Value))
                .ToList();
        }

        public string Name { get; }

        public MetadataReader Reader { get; }

        public static string NameOf(MetadataReader reader, TypeDefinitionHandle handle)
        {
            var type = reader.GetTypeDefinition(handle);
            var declaring = type.GetDeclaringType();
            var name = reader.GetString(type.Name);
            return !declaring.IsNil ? NameOf(reader, declaring) + "/" + name : Join(reader.GetString(type.Namespace), name);
        }

        public static string NameOf(MetadataReader reader, TypeReferenceHandle handle)
        {
            var type = reader.GetTypeReference(handle);
            var name = reader.GetString(type.Name);
            return type.ResolutionScope.Kind == HandleKind.TypeReference
                ? NameOf(reader, (TypeReferenceHandle)type.ResolutionScope) + "/" + name
                : Join(reader.GetString(type.Namespace), name);
        }

        public void Dispose() => this._file.Dispose();

        public string NameOf(TypeDefinitionHandle handle) => NameOf(this.Reader, handle);

        public string ClassKey(TypeDefinitionHandle handle)
        {
            // The code of an async method or a lambda is in a nested class of the compiler, which repeats the type parameters.
            while (this.Reader.GetString(this.Reader.GetTypeDefinition(handle).Name).StartsWith('<'))
            {
                handle = this.Reader.GetTypeDefinition(handle).GetDeclaringType();
            }

            return this.NameOf(handle);
        }

        /// <summary>Gets the written method to which the code belongs: the code of an async method or a lambda is in a class of the compiler.</summary>
        /// <param name="handle">The method with the code.</param>
        /// <returns>The class and the name of the written method.</returns>
        public (string Type, string Name) OwnerOf(MethodDefinitionHandle handle)
        {
            var method = this.Reader.GetMethodDefinition(handle);
            var type = method.GetDeclaringType();
            var name = this.Reader.GetString(method.Name);
            var className = this.Reader.GetString(this.Reader.GetTypeDefinition(type).Name);
            var written = Regex.Match(name, "^<([^>]+)>").Groups[1].Value;
            if (written.Length == 0)
            {
                written = Regex.Match(className, "^<([^>]+)>").Groups[1].Value;
            }

            return (this.ClassKey(type), written.Length > 0 ? written : name);
        }

        public string MemberKey((string Type, string Name) member) => $"{member.Type}::{member.Name}";

        public (string Type, string Name) Describe(EntityHandle method)
        {
            if (method.Kind == HandleKind.MethodDefinition)
            {
                var definition = this.Reader.GetMethodDefinition((MethodDefinitionHandle)method);
                return (this.NameOf(definition.GetDeclaringType()), this.Reader.GetString(definition.Name));
            }

            var reference = this.Reader.GetMemberReference((MemberReferenceHandle)method);
            var type = reference.Parent.Kind switch
            {
                HandleKind.TypeReference => NameOf(this.Reader, (TypeReferenceHandle)reference.Parent),
                HandleKind.TypeDefinition => this.NameOf((TypeDefinitionHandle)reference.Parent),
                HandleKind.TypeSpecification => this.Reader.GetTypeSpecification((TypeSpecificationHandle)reference.Parent).DecodeSignature(TypeNames.Instance, null).Generic ?? string.Empty,
                _ => string.Empty,
            };
            return (type, this.Reader.GetString(reference.Name));
        }

        public string AttributeName(CustomAttributeHandle handle)
        {
            var constructor = this.Reader.GetCustomAttribute(handle).Constructor;
            return this.Describe(constructor).Type.Split('.')[^1];
        }

        /// <summary>Gets the properties of a type which are written as JSON.</summary>
        /// <param name="type">The type.</param>
        /// <returns>The properties.</returns>
        public IEnumerable<PropertyDefinition> JsonProperties(TypeDefinition type)
        {
            foreach (var property in type.GetProperties().Select(this.Reader.GetPropertyDefinition))
            {
                var getter = property.GetAccessors().Getter;
                if (!getter.IsNil
                    && (this.Reader.GetMethodDefinition(getter).Attributes & (MethodAttributes.MemberAccessMask | MethodAttributes.Static)) == MethodAttributes.Public
                    && !property.GetCustomAttributes().Any(attribute => this.AttributeName(attribute) == "JsonIgnoreAttribute"))
                {
                    yield return property;
                }
            }
        }

        public bool IsNumber(TypeDefinitionHandle handle)
        {
            var type = this.Reader.GetTypeDefinition(handle).BaseType;
            return type.Kind == HandleKind.TypeReference && NameOf(this.Reader, (TypeReferenceHandle)type) == "System.Enum";
        }

        /// <summary>Gets the generic methods which the code of a method calls.</summary>
        /// <param name="method">The method.</param>
        /// <returns>The calls.</returns>
        public IEnumerable<MethodSpecificationHandle> CalledSpecifications(MethodDefinition method)
        {
            if (method.RelativeVirtualAddress == 0)
            {
                yield break;
            }

            var code = this._file.GetMethodBody(method.RelativeVirtualAddress).GetILContent();
            var count = this.Reader.GetTableRowCount(TableIndex.MethodSpec);
            for (var i = 0; i + 4 < code.Length; i++)
            {
                // call, callvirt and ldftn (FE 06) with the number of a row of the table of generic methods.
                if ((code[i] is 0x28 or 0x6F or 0x06) && code[i + 4] == (byte)TableIndex.MethodSpec)
                {
                    var row = code[i + 1] | (code[i + 2] << 8) | (code[i + 3] << 16);
                    if (row > 0 && row <= count)
                    {
                        yield return MetadataTokens.MethodSpecificationHandle(row);
                    }
                }
            }
        }

        public bool KeepsNames(TypeDefinitionHandle handle)
        {
            var name = this.NameOf(handle);
            var outer = name.Split('/')[0];
            var space = outer.Contains('.') ? outer[..outer.LastIndexOf('.')] : string.Empty;
            return this.IsPublic(handle)
                || this.HasFixedNames(handle)
                || this._keptNamespaces.Any(pattern => pattern.IsMatch(space))
                || this._keptTypes.Any(pattern => pattern.IsMatch(name))
                || this.Reader.GetTypeDefinition(handle).GetCustomAttributes().Any(attribute => this.AttributeName(attribute) == "ObfuscationAttribute");
        }

        /// <summary>Whether every property says its name in the JSON itself, and the type is made without arguments, whose names the package removes.</summary>
        private bool HasFixedNames(TypeDefinitionHandle handle)
        {
            var type = this.Reader.GetTypeDefinition(handle);
            var constructors = type.GetMethods().Select(this.Reader.GetMethodDefinition)
                .Where(method => this.Reader.GetString(method.Name) == ".ctor" && (method.Attributes & MethodAttributes.MemberAccessMask) == MethodAttributes.Public);
            return constructors.All(method => method.DecodeSignature(TypeNames.Instance, null).ParameterTypes.IsEmpty)
                && this.JsonProperties(type).All(property => property.GetCustomAttributes().Any(attribute => this.AttributeName(attribute) == "JsonPropertyNameAttribute"));
        }

        private static string Join(string space, string name) => space.Length > 0 ? space + "." + name : name;

        private static Regex ToPattern(string name) => new("^" + Regex.Escape(name).Replace("\\*", ".*") + "$", RegexOptions.CultureInvariant);

        private bool IsPublic(TypeDefinitionHandle handle)
        {
            var type = this.Reader.GetTypeDefinition(handle);
            return (type.Attributes & TypeAttributes.VisibilityMask) switch
            {
                TypeAttributes.Public => true,
                TypeAttributes.NestedPublic => this.IsPublic(type.GetDeclaringType()),
                _ => false,
            };
        }
    }
}

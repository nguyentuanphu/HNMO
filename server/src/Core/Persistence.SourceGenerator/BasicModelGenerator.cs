// <copyright file="BasicModelGenerator.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.SourceGenerator;

using System.Reflection;
using System.Text;
using HNMO.Annotations;

/// <summary>
/// Creates the simple stored classes. Each one derives from its type of the data model and adds an identifier,
/// lists which are never missing, and properties with the prefix "Raw", which have the stored classes as types.
/// </summary>
/// <remarks>
/// It reports no diagnostics of a compiler, because it is a program. The spec leaves that open. A registry of the types isn't made here.
/// Unconfirmed: a reference to a type without a stored class stops the generator.
/// </remarks>
public class BasicModelGenerator : IUnboundSourceGenerator
{
    private const string Configuration = "global::HNMO.DataModel.Configuration.GameConfiguration";

    /// <inheritdoc />
    public IEnumerable<(string Name, string Source)> GenerateSources() => ModelTypes.All.Select(x => (x.Name, Generate(x)));

    private static string Generate(Type type)
    {
        var name = type.Name;
        var members = new List<string>();
        AddConstructors(members, type);
        if (type.GetProperty("Id") is null)
        {
            members.Add("public Guid Id { get; set; }");
        }

        foreach (var property in type.GetNavigations())
        {
            if (!property.PropertyType.IsGenericType)
            {
                AddReference(members, property);
            }
            else if (property.IsCollection() && !property.PropertyType.GetGenericArguments()[0].IsPrimitive)
            {
                AddCollection(members, property);
            }
        }

        // Only an attribute of the type itself counts. ChatServerEndpoint has just the one of its base type, whose clone it keeps.
        if (type.IsDefined(typeof(CloneableAttribute), false))
        {
            members.Add($$"""
                public override {{type.FullName()}} Clone({{Configuration}} gameConfiguration)
                {
                    var clone = new {{name}}();
                    clone.AssignValuesOf(this, gameConfiguration);
                    return clone;
                }
                """);
            members.Add($$"""
                public override void AssignValuesOf({{type.FullName()}} other, {{Configuration}} gameConfiguration)
                {
                    base.AssignValuesOf(other, gameConfiguration);
                    this.Id = other.GetId();
                }
                """);
        }

        members.Add("public override bool Equals(object obj) => obj is IIdentifiable other ? other.Id == this.Id : base.Equals(obj);");
        members.Add("public override int GetHashCode() => this.Id.GetHashCode();");
        members.Add($"public {name} Convert() => this;");
        return Assemble(type, members);
    }

    private static void AddConstructors(List<string> members, Type type)
    {
        var constructors = type.GetConstructors().Where(x => x.GetParameters().Length > 0).ToList();
        if (constructors.Count > 0 && type.GetConstructor(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, Type.EmptyTypes) is not null)
        {
            members.Add($$"""
                public {{type.Name}}()
                {
                }
                """);
        }

        members.AddRange(constructors.Select(x => $$"""
            public {{type.Name}}({{x.Parameters()}})
                : base({{string.Join(", ", x.GetParameters().Select(parameter => $"@{parameter.Name}"))}})
            {
            }
            """));
    }

    private static void AddReference(List<string> members, PropertyInfo property)
    {
        var name = property.Name;
        var stored = GetStoredName(property.PropertyType);
        var access = GetSetterAccess(property);
        members.Add($$"""
            [JsonPropertyName("{{name.ToCamelCase()}}")]
            public {{stored}} Raw{{name}}
            {
                get => base.{{name}} as {{stored}};{{(access is null ? string.Empty : $"\n    set => base.{name} = value;")}}
            }
            """);
        members.Add($$"""
            [JsonIgnore]
            public override {{property.PropertyType.FullName()}} {{name}}
            {
                get => base.{{name}};{{(access is null ? string.Empty : $"\n    {access}set => base.{name} = value;")}}
            }
            """);
    }

    private static void AddCollection(List<string> members, PropertyInfo property)
    {
        var name = property.Name;
        var element = property.PropertyType.GetGenericArguments()[0];
        var stored = GetStoredName(element);
        var isList = property.PropertyType.GetGenericTypeDefinition() == typeof(IList<>);
        var access = GetSetterAccess(property);
        var setter = access is null ? string.Empty : $$"""


                {{access}}set
                {
                    var items = value.ToList();
                    this.{{name}}.Clear();
                    items.ForEach(this.{{name}}.Add);
                }
            """;
        members.Add($$"""
            [JsonPropertyName("{{name.ToCamelCase()}}")]
            public {{(isList ? "IList" : "ICollection")}}<{{stored}}> Raw{{name}} { get; } = new List<{{stored}}>();
            """);
        members.Add($"private {property.PropertyType.FullName()} _adapterOf{name};");
        members.Add($$"""
            [JsonIgnore]
            public override {{property.PropertyType.FullName()}} {{name}}
            {
                get => this._adapterOf{{name}} ??= new {{(isList ? "ListAdapter" : "CollectionAdapter")}}<{{element.FullName()}}, {{stored}}>(this.Raw{{name}});{{setter}}
            }
            """);
    }

    private static string? GetSetterAccess(PropertyInfo property) => property.SetMethod switch
    {
        { IsPublic: true } => string.Empty,
        { IsFamily: true } => "protected ",
        _ => null,
    };

    /// <summary>Gets the name of the stored class. The guild of the interfaces has none, but the one of the data model below it has the same name.</summary>
    private static string GetStoredName(Type type) => ModelTypes.All.Any(x => x.Name == type.Name && x.IsAssignableTo(type))
        ? type.Name
        : throw new InvalidOperationException($"There is no stored class for {type}.");

    private static string Assemble(Type type, IEnumerable<string> members)
    {
        var result = new StringBuilder($$"""
            // <auto-generated>
            // Made by HNMO.Persistence.SourceGenerator from the data model. Change the data model and run the generator again.
            // </auto-generated>

            namespace HNMO.Persistence.BasicModel;

            using System;
            using System.Collections.Generic;
            using System.Linq;
            using System.Text.Json.Serialization;
            using HNMO.Persistence.Json;

            /// <summary>The simple stored class of <see cref="{{type.FullName()}}"/>.</summary>
            public partial class {{type.Name}} : {{type.FullName()}}, IIdentifiable, IConvertibleTo<{{type.Name}}>
            {
            """);
        result.Append('\n').AppendJoin("\n\n", members.Select(member => string.Join('\n', member.ReplaceLineEndings("\n").Split('\n').Select(line => line.Length == 0 ? line : $"    {line}"))));
        return result.Append("\n}\n").Replace("\r\n", "\n").ToString();
    }
}

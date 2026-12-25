// <copyright file="EntityModelGenerator.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.SourceGenerator;

using System.Reflection;
using System.Text;
using HNMO.AttributeSystem;
using HNMO.DataModel.Composition;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Quests;
using HNMO.DataModel.Entities;

/// <summary>
/// Creates the classes which are stored in the database (section 2.2 of the persistence-ef spec). Each one derives from its type of the data model and
/// adds the identifiers of the objects it refers to, and properties with the prefix "Raw", which have the stored classes as types.
/// </summary>
/// <remarks>Lists which don't own their objects are stored in tables of their own. Their classes have the names of both types.</remarks>
public class EntityModelGenerator : IUnboundSourceGenerator
{
    /// <summary>These types have no table. One is only the base of others, the other one isn't used by any stored type.</summary>
    private static readonly Type[] TypesWithoutTable = [typeof(Gate), typeof(LevelDependentDamage)];

    private static IEnumerable<Type> StoredTypes => ModelTypes.All.Except(TypesWithoutTable);

    /// <inheritdoc />
    public IEnumerable<(string Name, string Source)> GenerateSources() => StoredTypes.Select(x => (x.Name, Generate(x)))
        .Concat(StoredTypes.SelectMany(GetSharedCollections).Select(x => (GetJoinName(x), GenerateJoin(x))));

    private static string Generate(Type type)
    {
        var members = new List<string>();

        // The constructor of the data model doesn't use the property, so the column would stay empty.
        var references = type.GetNavigations().Where(x => !x.PropertyType.IsGenericType).ToDictionary(x => x.Name, StringComparer.OrdinalIgnoreCase);
        members.AddConstructors(type, x => references.TryGetValue(x.Name!, out var reference) ? $"this.{reference.Name}Id = @{x.Name}.GetStoredId();" : null);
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
            else if (property.IsCollection())
            {
                AddCollection(members, property);
            }
        }

        members.AddClone(type);
        members.Add("public override bool Equals(object obj) => obj is IIdentifiable other ? other.Id == this.Id : base.Equals(obj);");
        members.Add("public override int GetHashCode() => this.Id.GetHashCode();");
        return Assemble($"The stored class of <see cref=\"{type.FullName()}\"/>", $"{type.Name} : {type.FullName()}, IIdentifiable", type.Name, GetSchema(type), members);
    }

    private static string GenerateJoin(PropertyInfo property)
    {
        var owner = property.ReflectedType!.StoredName();
        var target = property.PropertyType.GetGenericArguments()[0].StoredName();
        var name = GetJoinName(property);
        string[] members =
        [
            $"public Guid {owner}Id {{ get; set; }}",
            $"public {owner} {owner} {{ get; set; }}",
            $"public Guid {target}Id {{ get; set; }}",
            $"public {target} {target} {{ get; set; }}",
        ];
        return Assemble($"An entry of <see cref=\"{property.ReflectedType!.FullName()}.{property.Name}\"/>", name, name, GetSchema(property.ReflectedType!), members);
    }

    private static void AddReference(List<string> members, PropertyInfo property)
    {
        var name = property.Name;
        var stored = property.PropertyType.StoredName();
        members.Add($"public Guid? {name}Id {{ get; set; }}");
        members.Add($$"""
            {{(IsLinkToParent(property) ? "[IsLinkToParent]\n" : string.Empty)}}public {{stored}} Raw{{name}}
            {
                get => base.{{name}} as {{stored}};
                set => base.{{name}} = value;
            }
            """);
        members.Add($$"""
            [NotMapped]
            public override {{property.PropertyType.FullName()}} {{name}}
            {
                get => base.{{name}};
                {{property.SetterAccess()}}set
                {
                    base.{{name}} = value;
                    this.{{name}}Id = value.GetStoredId();
                }
            }
            """);
    }

    private static void AddCollection(List<string> members, PropertyInfo property)
    {
        var name = property.Name;
        var element = property.PropertyType.GetGenericArguments()[0];
        var isList = property.PropertyType.GetGenericTypeDefinition() == typeof(IList<>);
        string adapter;
        if (element.IsPrimitive)
        {
            members.Add($"private string _textOf{name};");

            // The database gives the text under the name of the column, so that it can't be read into the numbers.
            members.Add($$"""
                [Column("{{name}}")]
                [global::System.Text.Json.Serialization.JsonPropertyName("{{name}}")]
                public string Raw{{name}}
                {
                    get => this._textOf{{name}};
                    set
                    {
                        this._textOf{{name}} = value;
                        this._adapterOf{{name}} = null;
                    }
                }
                """);
            adapter = $"CollectionToStringAdapter<{element.FullName()}>(this._textOf{name}, text => this._textOf{name} = text)";
        }
        else if (IsOwned(property))
        {
            var stored = element.StoredName();
            members.Add($"public {(isList ? "IList" : "ICollection")}<{stored}> Raw{name} {{ get; }} = new List<{stored}>();");
            adapter = $"{(isList ? "ListAdapter" : "CollectionAdapter")}<{element.FullName()}, {stored}>(this.Raw{name})";
        }
        else
        {
            var owner = property.ReflectedType!.Name;
            var stored = element.StoredName();
            var join = GetJoinName(property);
            members.Add($"public ICollection<{join}> Joined{name} {{ get; }} = new List<{join}>();");
            adapter = $"ManyToManyCollectionAdapter<{element.FullName()}, {stored}, {join}>(this.Joined{name}, x => x.{stored}, x => new() {{ {owner} = this, {owner}Id = this.Id, {stored} = x, {stored}Id = x.Id }})";
        }

        members.Add($"private {property.PropertyType.FullName()} _adapterOf{name};");
        members.Add($$"""
            [NotMapped]{{(element.IsPrimitive ? "\n[global::System.Text.Json.Serialization.JsonIgnore]" : string.Empty)}}
            public override {{property.PropertyType.FullName()}} {{name}}
            {
                get => this._adapterOf{{name}} ??= new {{adapter}};

                {{property.SetterAccess()}}set
                {
                    var items = value.ToList();
                    this.{{name}}.Clear();
                    items.ForEach(this.{{name}}.Add);
                }
            }
            """);
    }

    /// <summary>Gets the lists whose objects belong to somebody else.</summary>
    private static IEnumerable<PropertyInfo> GetSharedCollections(Type type)
        => type.GetNavigations().Where(x => x.IsCollection() && !x.PropertyType.GetGenericArguments()[0].IsPrimitive && !IsOwned(x));

    /// <summary>Determines whether the objects belong to the one with the property. The members of a guild do, although the data model doesn't mark them.</summary>
    private static bool IsOwned(PropertyInfo property)
        => property.IsDefined(typeof(MemberOfAggregateAttribute), true) || property.PropertyType == typeof(ICollection<GuildMember>);

    /// <summary>
    /// Determines whether a reference leads to the object which owns this one. The giver of a quest is just a monster.
    /// The quest belongs to it by another column.
    /// </summary>
    private static bool IsLinkToParent(PropertyInfo property)
        => property.ReflectedType != typeof(QuestDefinition)
           && property.PropertyType.GetNavigations().Any(x => x.IsCollection() && IsOwned(x) && x.PropertyType.GetGenericArguments()[0] == property.ReflectedType);

    private static string GetJoinName(PropertyInfo property) => property.ReflectedType!.StoredName() + property.PropertyType.GetGenericArguments()[0].StoredName();

    private static string GetSchema(Type type) => type switch
    {
        _ when type == typeof(StatAttribute) => "data",
        _ when type.Name is "Guild" or "GuildMember" => "guild",
        _ when type.Name is "Friend" => "friend",
        _ when type.Namespace!.StartsWith("HNMO.DataModel.Configuration", StringComparison.Ordinal) => "config",
        _ when type.Namespace is "HNMO.DataModel.Attributes" or "HNMO.AttributeSystem" or "HNMO.Core.PlugIns" => "config",
        _ => "data",
    };

    private static string Assemble(string summary, string declaration, string table, string schema, IEnumerable<string> members)
        => new StringBuilder($$"""
            // <auto-generated>
            // Made by HNMO.Persistence.SourceGenerator from the data model. Change the data model and run the generator again.
            // </auto-generated>

            namespace HNMO.Persistence.EntityFramework.Model;

            using System;
            using System.Collections.Generic;
            using System.ComponentModel.DataAnnotations.Schema;
            using System.Linq;

            /// <summary>{{summary}}.</summary>
            [Table("{{table}}", Schema = "{{schema}}")]
            public partial class {{declaration}}
            {
            """).AppendMembers(members);
}

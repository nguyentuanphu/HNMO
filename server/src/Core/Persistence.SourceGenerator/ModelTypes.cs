// <copyright file="ModelTypes.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.SourceGenerator;

using System.Reflection;
using HNMO.AttributeSystem;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Attributes;
using HNMO.Interfaces;

/// <summary>Finds what has to be stored.</summary>
internal static class ModelTypes
{
    /// <summary>
    /// Gets the types, at first the ones of the data model which everybody can create.
    /// </summary>
    public static IReadOnlyList<Type> All { get; } =
    [
        .. typeof(PowerUpDefinition).Assembly.GetTypes().Where(x => x is { IsPublic: true, IsClass: true, IsSealed: false, IsAbstract: false } && x.GetConstructor(Type.EmptyTypes) is not null),
        typeof(AttributeDefinition),
        typeof(StatAttribute),
        typeof(ConstValueAttribute),
        typeof(AttributeRelationship),
        typeof(LetterHeader),
        typeof(Friend),
        typeof(PlugInConfiguration),
    ];

    /// <summary>Gets the properties which lead to other objects and can be overridden.</summary>
    /// <param name="type">The type.</param>
    /// <returns>The properties.</returns>
    public static IEnumerable<PropertyInfo> GetNavigations(this Type type)
        => type.GetProperties().Where(x => x.GetMethod is { IsVirtual: true, IsFinal: false } && x.GetIndexParameters().Length == 0 && !x.PropertyType.IsValueType && !x.PropertyType.IsArray);

    /// <summary>Determines whether a property is a list of objects or values.</summary>
    /// <param name="property">The property.</param>
    /// <returns><c>true</c>, if it is a list.</returns>
    public static bool IsCollection(this PropertyInfo property)
        => property.PropertyType.IsGenericType && (property.PropertyType.GetGenericTypeDefinition() == typeof(ICollection<>) || property.PropertyType.GetGenericTypeDefinition() == typeof(IList<>));
}

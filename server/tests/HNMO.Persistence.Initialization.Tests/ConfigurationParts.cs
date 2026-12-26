// <copyright file="ConfigurationParts.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using System.Collections;
using System.Reflection;
using HNMO.DataModel.Composition;
using HNMO.DataModel.Configuration;
using HNMO.Persistence;

/// <summary>
/// Goes through all parts of a <see cref="GameConfiguration"/>, without a list of the types.
/// </summary>
internal static class ConfigurationParts
{
    private static readonly HashSet<Type> Types = [.. GetTypes()];

    /// <summary>Gets the types of all parts of the configuration, whose changes are published to the running game.</summary>
    /// <returns>The types.</returns>
    public static List<Type> GetTypes()
    {
        var types = new List<Type> { typeof(GameConfiguration) };
        for (var i = 0; i < types.Count; i++)
        {
            types.AddRange(GetPartProperties(types[i])
                .Select(property => property.PropertyType.IsGenericType ? property.PropertyType.GetGenericArguments()[0] : property.PropertyType)
                .Where(type => type is { IsClass: true, IsAbstract: false } && type.IsConfigurationType() && !types.Contains(type))
                .Distinct()
                .ToList());
        }

        return types;
    }

    /// <summary>Gets the type of the data model of a part.</summary>
    /// <param name="part">The part.</param>
    /// <returns>The type; <c>null</c>, if it isn't a part of the configuration.</returns>
    public static Type? GetModelType(object part)
    {
        var type = part.GetType();
        while (type is not null && !Types.Contains(type))
        {
            type = type.BaseType;
        }

        return type;
    }

    /// <summary>Gets all parts of a configuration, itself included.</summary>
    /// <param name="configuration">The configuration.</param>
    /// <returns>The parts.</returns>
    public static HashSet<object> Of(GameConfiguration configuration)
    {
        var parts = new HashSet<object>(ReferenceEqualityComparer.Instance);
        Add(configuration, parts);
        return parts;
    }

    private static void Add(object part, HashSet<object> parts)
    {
        if (GetModelType(part) is not { } type || !parts.Add(part))
        {
            return;
        }

        foreach (var value in GetPartProperties(type).Select(property => property.GetValue(part)))
        {
            foreach (var child in value as IEnumerable ?? new[] { value })
            {
                if (child is not null)
                {
                    Add(child, parts);
                }
            }
        }
    }

    private static IEnumerable<PropertyInfo> GetPartProperties(Type type)
        => type.GetProperties().Where(property => property.IsDefined(typeof(MemberOfAggregateAttribute)));
}

// <copyright file="TypeHelper.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

using System.Collections.Concurrent;
using System.Reflection;

/// <summary>Finds and creates stored types.</summary>
public static class TypeHelper
{
    private const string ConfigurationNamespace = "HNMO.DataModel.Configuration";

    private static readonly HashSet<string> ConfigurationTypeNames = ["AttributeRelationship", "PlugInConfiguration", "ConstValueAttribute"];

    private static readonly ConcurrentDictionary<(Assembly Origin, Type BaseType), StoredType?> StoredTypes = new();

    /// <summary>Gets the stored type of a type of the model.</summary>
    /// <param name="origin">The assembly of the stored types.</param>
    /// <param name="baseType">The type of the model. A type of the assembly is returned as it is.</param>
    /// <returns>The stored type. Unconfirmed: <c>null</c>, if there is none.</returns>
    public static Type? GetPersistentTypeOf(this Assembly origin, Type baseType) => FindStoredType(origin, baseType)?.Type;

    /// <summary>Creates a stored object.</summary>
    /// <typeparam name="T">The type of the model.</typeparam>
    /// <param name="origin">The assembly of the stored types.</param>
    /// <param name="args">The arguments of the constructor.</param>
    /// <returns>The object.</returns>
    public static T CreateNew<T>(this Assembly origin, params object?[] args)
        where T : class
        => (T)CreateNew(origin, typeof(T), args);

    /// <summary>Creates a stored object.</summary>
    /// <param name="origin">The assembly of the stored types.</param>
    /// <param name="type">The type of the model.</param>
    /// <param name="args">The arguments of the constructor.</param>
    /// <returns>The object.</returns>
    /// <exception cref="ArgumentException">There is no stored type.</exception>
    public static object CreateNew(this Assembly origin, Type type, params object?[] args)
    {
        var stored = FindStoredType(origin, type) ?? throw new ArgumentException($"The assembly {origin.GetName().Name} has no stored type for {type}.", nameof(type));
        return (args.Length == 0 ? stored.Registered?.CreateInstance() : null) ?? Activator.CreateInstance(stored.Type, args)!;
    }

    /// <summary>Determines whether a type belongs to the configuration of the game.</summary>
    /// <param name="type">The type.</param>
    /// <returns><c>true</c>, if it belongs to it.</returns>
    public static bool IsConfigurationType(this Type type)
        => IsInConfigurationNamespace(type)
           || IsInConfigurationNamespace(type.BaseType)
           || type.Name.Contains("Definition", StringComparison.Ordinal)
           || ConfigurationTypeNames.Contains(type.Name);

    private static bool IsInConfigurationNamespace(Type? type) => type?.Namespace?.StartsWith(ConfigurationNamespace, StringComparison.Ordinal) is true;

    private static StoredType? FindStoredType(Assembly origin, Type baseType)
        => StoredTypes.GetOrAdd((origin, baseType), static key => SearchStoredType(key.Origin, key.BaseType));

    private static StoredType? SearchStoredType(Assembly origin, Type baseType)
    {
        var registered = origin.GetCustomAttribute<PersistentTypeRegistryAttribute>() is { } attribute
            ? ((IPersistentTypeRegistry)Activator.CreateInstance(attribute.RegistryType, nonPublic: true)!).Types
            : [];
        if (baseType.Assembly == origin)
        {
            return new(baseType, registered.FirstOrDefault(x => x.Type == baseType));
        }

        if (registered.FirstOrDefault(x => x.Type.BaseType == baseType) is { } entry)
        {
            return new(entry.Type, entry);
        }

        return origin.GetTypes().FirstOrDefault(x => x.BaseType == baseType) is { } type ? new(type, null) : null;
    }

    private sealed record StoredType(Type Type, PersistentType? Registered);
}

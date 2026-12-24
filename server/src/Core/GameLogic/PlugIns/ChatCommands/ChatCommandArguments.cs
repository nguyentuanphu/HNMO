// <copyright file="ChatCommandArguments.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.Collections.Concurrent;
using System.ComponentModel.DataAnnotations;
using System.Reflection;

/// <summary>Knows the properties of all types with values of commands. Generated code tells them when an assembly is loaded.</summary>
public static class ChatCommandArguments
{
    private static readonly ConcurrentDictionary<Type, IReadOnlyList<ChatCommandArgumentProperty>> Known = new();

    /// <summary>Tells the properties of a type.</summary>
    /// <param name="argumentsType">The type.</param>
    /// <param name="properties">The properties, those of the type itself before those of its base.</param>
    public static void Register(Type argumentsType, IReadOnlyList<ChatCommandArgumentProperty> properties) => Known[argumentsType] = properties;

    /// <summary>Gets the properties of a type. If nobody has told them, they are looked up.</summary>
    /// <param name="argumentsType">The type.</param>
    /// <returns>The properties.</returns>
    public static IReadOnlyList<ChatCommandArgumentProperty> GetProperties(Type argumentsType) => Known.GetOrAdd(argumentsType, CreatePropertiesByReflection);

    /// <summary>Looks up the properties of a type.</summary>
    /// <param name="argumentsType">The type.</param>
    /// <returns>The same properties as those of the generated code.</returns>
    public static IReadOnlyList<ChatCommandArgumentProperty> CreatePropertiesByReflection(Type argumentsType)
    {
        var result = new List<ChatCommandArgumentProperty>();
        for (var type = argumentsType; type is not null && type != typeof(object); type = type.BaseType)
        {
            foreach (var property in type.GetProperties(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly))
            {
                if (property.SetMethod is not null && property.GetIndexParameters().Length == 0 && result.TrueForAll(x => x.Name != property.Name))
                {
                    result.Add(new(
                        property.Name,
                        property.PropertyType,
                        property.GetCustomAttribute<ArgumentAttribute>(),
                        property.GetCustomAttribute<ValidValuesAttribute>(),
                        property.GetCustomAttribute<RangeAttribute>(),
                        property.GetCustomAttribute<ValueReferenceAttribute>(),
                        property.SetValue));
                }
            }
        }

        return result;
    }
}

// <copyright file="StoredCopy.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using System.Collections;
using System.Reflection;
using HNMO.DataModel.Composition;
using HNMO.Persistence;

/// <summary>Copies stored objects with everything which belongs to them. No context knows the copies, so they are never saved.</summary>
internal static class StoredCopy
{
    /// <summary>Makes a copy.</summary>
    /// <typeparam name="T">The type.</typeparam>
    /// <param name="source">The original.</param>
    /// <returns>The copy. It has its own identifier, and it shares with the original only what belongs to the configuration.</returns>
    public static T Create<T>(T source)
        where T : class
        => (T)CreateObject(source);

    private static object CreateObject(object source)
    {
        var result = Activator.CreateInstance(source.GetType())!;
        source.GetType().GetProperty(nameof(IIdentifiable.Id))?.SetValue(result, Guid.NewGuid());
        foreach (var property in GetModelType(source.GetType()).GetProperties(BindingFlags.Instance | BindingFlags.Public))
        {
            if (property.Name == nameof(IIdentifiable.Id)
                || property.GetIndexParameters().Length > 0
                || property.IsDefined(typeof(TransientAttribute), true)
                || property.GetValue(source) is not { } value)
            {
                continue;
            }

            var isPart = property.IsDefined(typeof(MemberOfAggregateAttribute), true);
            if (GetElementType(property.PropertyType) is { } element)
            {
                var add = typeof(ICollection<>).MakeGenericType(element).GetMethod(nameof(ICollection<object>.Add))!;
                var target = property.GetValue(result);
                foreach (var item in (IEnumerable)value)
                {
                    add.Invoke(target, [isPart ? CreateObject(item) : item]);
                }
            }
            else if (property.GetSetMethod(true) is not null)
            {
                property.SetValue(result, value is Array array ? array.Clone() : isPart ? CreateObject(value) : value);
            }
        }

        return result;
    }

    /// <summary>Gets the type of the model, which the stored class of the same name extends by things for the database.</summary>
    private static Type GetModelType(Type type)
    {
        while (type.BaseType is { } parent && parent.Name == type.Name)
        {
            type = parent;
        }

        return type;
    }

    private static Type? GetElementType(Type type)
        => type.IsGenericType && (type.GetGenericTypeDefinition() == typeof(ICollection<>) || type.GetGenericTypeDefinition() == typeof(IList<>)) ? type.GetGenericArguments()[0] : null;
}

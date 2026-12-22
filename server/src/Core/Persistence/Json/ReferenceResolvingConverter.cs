// <copyright file="ReferenceResolvingConverter.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Json;

using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;

/// <summary>Reads a stored class which has no generated converter. It finds the properties by looking at the class.</summary>
/// <typeparam name="T">The class.</typeparam>
/// <param name="ignoredTypes">The types of the properties which are left out.</param>
/// <remarks>
/// The rules for the properties are the ones of the generator (section 5.6 of its spec), with one difference: if the objects behind a
/// <c>Joined</c> property can't be found, only this property is left out, and not the whole class.
/// </remarks>
public class ReferenceResolvingConverter<T>(params Type[] ignoredTypes)
    : ReferenceResolvingConverterBase<T>([.. Accessors.Select(x => x.Property)], ignoredTypes)
    where T : class, IIdentifiable, new()
{
    private static readonly IReadOnlyList<Accessor> Accessors = [.. FindAccessors()];

    private delegate void Reader(ReferenceResolvingConverter<T> converter, ref Utf8JsonReader reader, T target, JsonSerializerOptions options);

    /// <inheritdoc />
    protected override void ReadPropertyValue(int index, ref Utf8JsonReader reader, T target, JsonSerializerOptions options)
        => Accessors[index].Read(this, ref reader, target, options);

    /// <inheritdoc />
    protected override void ReadCollectionItem(int index, ref Utf8JsonReader reader, T target, JsonSerializerOptions options)
        => Accessors[index].Read(this, ref reader, target, options);

    private static IEnumerable<Accessor> FindAccessors()
    {
        var properties = FindProperties().ToDictionary(x => x.Name);
        foreach (var property in properties.Values)
        {
            var name = property.GetCustomAttribute<JsonPropertyNameAttribute>()?.Name ?? property.Name;
            var element = GetElementType(property.PropertyType);
            if (element is not null && property.Name.StartsWith("Raw", StringComparison.Ordinal))
            {
                yield return CreateAdder(name, property, element, element, true);
            }
            else if (element is not null && property.Name.StartsWith("Joined", StringComparison.Ordinal))
            {
                var baseName = property.Name["Joined".Length..];
                if (properties.TryGetValue(baseName, out var collection)
                    && GetElementType(collection.PropertyType) is { } baseElement
                    && element.GetProperties().FirstOrDefault(x => x.PropertyType.BaseType == baseElement)?.PropertyType is { } joined)
                {
                    yield return CreateAdder(baseName, collection, baseElement, joined, true);
                }
            }
            else if (property.SetMethod is not null && !properties.ContainsKey("Joined" + property.Name))
            {
                yield return Create(nameof(CreateSetter), [property.PropertyType], name, property);
            }
            else if (element is not null && !properties.ContainsKey("Raw" + property.Name) && !properties.ContainsKey("Joined" + property.Name))
            {
                yield return CreateAdder(name, property, element, element, false);
            }
        }
    }

    private static IEnumerable<PropertyInfo> FindProperties()
    {
        var names = new HashSet<string>();
        for (var type = typeof(T); type is not null; type = type.BaseType)
        {
            foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            {
                if (property.GetIndexParameters().Length == 0 && names.Add(property.Name) && !Attribute.IsDefined(property, typeof(JsonIgnoreAttribute), true))
                {
                    yield return property;
                }
            }
        }
    }

    private static Type? GetElementType(Type type)
        => type.IsGenericType
            ? type.GetInterfaces().Prepend(type).FirstOrDefault(x => x.IsGenericType && x.GetGenericTypeDefinition() == typeof(ICollection<>))?.GenericTypeArguments[0]
            : null;

    private static Accessor CreateAdder(string name, PropertyInfo collection, Type element, Type value, bool onlyOnce)
        => Create(nameof(CreateAdder), [element, value], name, collection, onlyOnce);

    private static Accessor Create(string method, Type[] types, params object[] arguments)
        => (Accessor)typeof(ReferenceResolvingConverter<T>)
            .GetMethods(BindingFlags.NonPublic | BindingFlags.Static)
            .Single(x => x.Name == method && x.IsGenericMethodDefinition)
            .MakeGenericMethod(types)
            .Invoke(null, arguments)!;

    private static Accessor CreateSetter<TValue>(string name, PropertyInfo property)
    {
        var setValue = property.GetSetMethod(true)!.CreateDelegate<Action<T, TValue>>();
        return new(new(name, typeof(TValue), false), Read);

        void Read(ReferenceResolvingConverter<T> converter, ref Utf8JsonReader reader, T target, JsonSerializerOptions options)
        {
            var value = converter.ReadValue<TValue>(ref reader, options);
            if (value is not null)
            {
                setValue(target, value);
            }
        }
    }

    private static Accessor CreateAdder<TElement, TValue>(string name, PropertyInfo property, bool onlyOnce)
        where TValue : TElement
    {
        var getCollection = property.GetGetMethod(true)!.CreateDelegate<Func<T, ICollection<TElement>>>();
        return new(new(name, typeof(TValue), true), Read);

        void Read(ReferenceResolvingConverter<T> converter, ref Utf8JsonReader reader, T target, JsonSerializerOptions options)
        {
            var value = converter.ReadValue<TValue>(ref reader, options);
            if (value is not null && getCollection(target) is { } collection && !(onlyOnce && collection.Contains(value)))
            {
                collection.Add(value);
            }
        }
    }

    private sealed record Accessor(ReferenceResolvingProperty Property, Reader Read);
}

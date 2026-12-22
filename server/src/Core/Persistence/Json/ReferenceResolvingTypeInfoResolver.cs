// <copyright file="ReferenceResolvingTypeInfoResolver.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Json;

using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

/// <summary>Describes the types of the stored classes, without looking at the classes while the server runs.</summary>
public class ReferenceResolvingTypeInfoResolver : IJsonTypeInfoResolver
{
    private static readonly ConcurrentDictionary<Type, Func<JsonSerializerOptions, JsonTypeInfo?>> Factories = new();

    private ReferenceResolvingTypeInfoResolver()
    {
    }

    /// <summary>Gets the only instance.</summary>
    public static ReferenceResolvingTypeInfoResolver Instance { get; } = new();

    /// <summary>Registers a type. The generated code calls it.</summary>
    /// <typeparam name="T">The type.</typeparam>
    /// <param name="converterFactory">Creates the usual converter of the type. It is <c>null</c>, if there is none.</param>
    public static void Register<T>(Func<JsonSerializerOptions, JsonConverter>? converterFactory)
        => Factories[typeof(T)] = options => (FindConverter<T>(options) ?? converterFactory?.Invoke(options)) is { } converter ? JsonMetadataServices.CreateValueInfo<T>(options, converter) : null;

    /// <inheritdoc />
    public JsonTypeInfo? GetTypeInfo(Type type, JsonSerializerOptions options)
    {
        if (!Factories.TryGetValue(type, out var factory))
        {
            RuntimeHelpers.RunModuleConstructor(type.Module.ModuleHandle);
            Factories.TryGetValue(type, out factory);
        }

        return factory?.Invoke(options);
    }

    private static JsonConverter? FindConverter<T>(JsonSerializerOptions options)
    {
        var converter = options.Converters.FirstOrDefault(x => x.CanConvert(typeof(T)));
        return converter is JsonConverterFactory factory ? factory.CreateConverter(typeof(T), options) : converter;
    }
}

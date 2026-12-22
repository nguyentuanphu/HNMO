// <copyright file="JsonObjectDeserializer.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Json;

using System.Collections.Concurrent;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using HNMO.AttributeSystem;
using HNMO.Core.PlugIns;
using HNMO.Interfaces;

/// <summary>Reads stored objects from JSON.</summary>
/// <remarks>
/// The options are expensive, and therefore kept as long as no other converter is registered.
/// Unconfirmed: the parameters, and that registered converters come before the own ones.
/// </remarks>
public class JsonObjectDeserializer
{
    private static readonly ConcurrentDictionary<Type, (int Version, JsonSerializerOptions Options)> KnownOptions = new();

    /// <summary>Reads an object.</summary>
    /// <typeparam name="T">The type of the object.</typeparam>
    /// <param name="stream">The stream with the JSON as UTF-8.</param>
    /// <param name="referenceHandler">The handler which knows the objects which were read before. It has to give the same resolver each time.</param>
    /// <returns>The object.</returns>
    public T? Deserialize<T>(Stream stream, ReferenceHandler referenceHandler)
    {
        using var call = RunningCallReferenceHandler.Start(referenceHandler);
        return JsonSerializer.Deserialize<T>(stream, this.GetOptions());
    }

    /// <summary>Adds what a derived class needs to the options. The result is kept for all objects of that class.</summary>
    /// <param name="options">The options.</param>
    protected virtual void Configure(JsonSerializerOptions options)
    {
    }

    private JsonSerializerOptions GetOptions()
    {
        var version = JsonConverterRegistry.Version;
        if (!KnownOptions.TryGetValue(this.GetType(), out var known) || known.Version != version)
        {
            known = (version, this.CreateOptions());
            KnownOptions[this.GetType()] = known;
        }

        return known.Options;
    }

    private JsonSerializerOptions CreateOptions()
    {
        var options = new JsonSerializerOptions
        {
            ReferenceHandler = new RunningCallReferenceHandler(),
            TypeInfoResolver = JsonTypeInfoResolver.Combine(
                ReferenceResolvingTypeInfoResolver.Instance,
                PersistenceJsonSerializerContext.Default,
                JsonSerializer.IsReflectionEnabledByDefault ? new DefaultJsonTypeInfoResolver() : null),
        };
        foreach (var converter in JsonConverterRegistry.Converters)
        {
            options.Converters.Add(converter);
        }

        options.Converters.Add(new LocalizedStringJsonConverter());
        options.Converters.Add(new ReferenceResolvingConverterFactory(typeof(ConstantElement)));
        this.Configure(options);
        return options;
    }
}

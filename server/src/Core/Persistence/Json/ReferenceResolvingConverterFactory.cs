// <copyright file="ReferenceResolvingConverterFactory.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Json;

using System.Text.Json;
using System.Text.Json.Serialization;

/// <summary>Makes the converters which read stored classes.</summary>
/// <param name="ignoredTypes">The types of the properties which are left out.</param>
public class ReferenceResolvingConverterFactory(params Type[] ignoredTypes) : JsonConverterFactory
{
    /// <inheritdoc />
    public override bool CanConvert(Type typeToConvert)
        => typeToConvert is { IsClass: true, IsAbstract: false, ContainsGenericParameters: false }
           && typeToConvert.IsAssignableTo(typeof(IIdentifiable))
           && typeToConvert.GetConstructor(Type.EmptyTypes) is not null;

    /// <inheritdoc />
    public override JsonConverter? CreateConverter(Type typeToConvert, JsonSerializerOptions options)
        => ReferenceResolvingConverterRegistry.TryCreate(typeToConvert, ignoredTypes)
           ?? (JsonConverter?)Activator.CreateInstance(typeof(ReferenceResolvingConverter<>).MakeGenericType(typeToConvert), [ignoredTypes]);
}

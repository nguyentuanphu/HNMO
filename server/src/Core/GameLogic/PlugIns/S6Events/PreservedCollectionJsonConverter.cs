// <copyright file="PreservedCollectionJsonConverter.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.S6Events;

using System.Text.Json;
using System.Text.Json.Serialization;

/// <summary>
/// Deserializes <typeparamref name="T"/> arrays and <see cref="List{T}"/> properties from either
/// plain JSON arrays (<c>[...]</c>) or legacy <c>ReferenceHandler.Preserve</c> wrappers (<c>{"$id":"...","$values":[...]}</c>).
/// </summary>
public sealed class PreservedCollectionJsonConverter : JsonConverterFactory
{
    /// <inheritdoc />
    public override bool CanConvert(Type typeToConvert)
    {
        ArgumentNullException.ThrowIfNull(typeToConvert);
        return typeToConvert.IsArray
            || (typeToConvert.IsGenericType && typeToConvert.GetGenericTypeDefinition() == typeof(List<>));
    }

    /// <inheritdoc />
    public override JsonConverter? CreateConverter(Type typeToConvert, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(typeToConvert);
        if (typeToConvert.IsArray)
        {
            var converterType = typeof(ArrayConverter<>).MakeGenericType(typeToConvert.GetElementType()!);
            return (JsonConverter)Activator.CreateInstance(converterType)!;
        }

        var listConverterType = typeof(ListConverter<>).MakeGenericType(typeToConvert.GetGenericArguments()[0]);
        return (JsonConverter)Activator.CreateInstance(listConverterType)!;
    }

    private static List<TElement> ReadItems<TElement>(ref Utf8JsonReader reader, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Null)
        {
            return [];
        }

        if (reader.TokenType == JsonTokenType.StartArray)
        {
            return ReadArray<TElement>(ref reader, options);
        }

        if (reader.TokenType == JsonTokenType.StartObject)
        {
            List<TElement>? values = null;
            while (reader.Read())
            {
                if (reader.TokenType == JsonTokenType.EndObject)
                {
                    return values ?? throw new JsonException($"Expected '$values' array when parsing {typeof(TElement).Name} collection object.");
                }

                if (reader.TokenType != JsonTokenType.PropertyName)
                {
                    throw new JsonException($"Unexpected token parsing collection object. Got {reader.TokenType}.");
                }

                var propName = reader.GetString();
                if (!reader.Read())
                {
                    throw new JsonException("Unexpected end of collection JSON object.");
                }

                if (string.Equals(propName, "$id", StringComparison.Ordinal))
                {
                    reader.Skip();
                }
                else if (string.Equals(propName, "$values", StringComparison.Ordinal))
                {
                    if (reader.TokenType != JsonTokenType.StartArray)
                    {
                        throw new JsonException($"Expected '$values' to be StartArray when parsing {typeof(TElement).Name} collection. Got {reader.TokenType}.");
                    }

                    values = ReadArray<TElement>(ref reader, options);
                }
                else
                {
                    throw new JsonException($"Unexpected property '{propName}' when parsing collection object.");
                }
            }

            throw new JsonException("Unterminated collection JSON object.");
        }

        throw new JsonException($"Unexpected token parsing {typeof(TElement).Name} collection. Expected StartArray or StartObject, got {reader.TokenType}.");
    }

    private static List<TElement> ReadArray<TElement>(ref Utf8JsonReader reader, JsonSerializerOptions options)
    {
        var items = new List<TElement>();
        while (reader.Read())
        {
            if (reader.TokenType == JsonTokenType.EndArray)
            {
                return items;
            }

            items.Add(JsonSerializer.Deserialize<TElement>(ref reader, options)!);
        }

        throw new JsonException("Unterminated collection JSON array.");
    }

    private static void WriteItems<TElement>(Utf8JsonWriter writer, IReadOnlyList<TElement>? items, JsonSerializerOptions options)
    {
        writer.WriteStartArray();
        if (items is not null)
        {
            for (var i = 0; i < items.Count; i++)
            {
                JsonSerializer.Serialize(writer, items[i], options);
            }
        }

        writer.WriteEndArray();
    }

    private sealed class ListConverter<TElement> : JsonConverter<List<TElement>>
    {
        public override bool HandleNull => true;

        public override List<TElement> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
            => ReadItems<TElement>(ref reader, options);

        public override void Write(Utf8JsonWriter writer, List<TElement> value, JsonSerializerOptions options)
            => WriteItems(writer, value, options);
    }

    private sealed class ArrayConverter<TElement> : JsonConverter<TElement[]>
    {
        public override bool HandleNull => true;

        public override TElement[] Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
            => [.. ReadItems<TElement>(ref reader, options)];

        public override void Write(Utf8JsonWriter writer, TElement[] value, JsonSerializerOptions options)
            => WriteItems(writer, value, options);
    }
}

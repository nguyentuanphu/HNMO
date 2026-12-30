// <copyright file="StringOrRawJsonConverter.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.S6Events;

using System.Text.Json;
using System.Text.Json.Serialization;

/// <summary>
/// Deserializes a string property accepting plain strings, <see langword="null"/>, or legacy JSON object/array payloads as raw JSON text.
/// </summary>
public sealed class StringOrRawJsonConverter : JsonConverter<string>
{
    /// <inheritdoc />
    public override bool HandleNull => true;

    /// <inheritdoc />
    public override string Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        return reader.TokenType switch
        {
            JsonTokenType.Null => string.Empty,
            JsonTokenType.String => reader.GetString() ?? string.Empty,
            JsonTokenType.StartObject or JsonTokenType.StartArray => ReadRawJson(ref reader),
            _ => throw new JsonException($"Unexpected token parsing string or legacy object. Got {reader.TokenType}."),
        };
    }

    /// <inheritdoc />
    public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options)
        => writer.WriteStringValue(value ?? string.Empty);

    private static string ReadRawJson(ref Utf8JsonReader reader)
    {
        using var document = JsonDocument.ParseValue(ref reader);
        return document.RootElement.GetRawText();
    }
}

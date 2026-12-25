// <copyright file="LocalizedStringJsonConverter.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

using System.Text.Json;
using System.Text.Json.Serialization;

/// <summary>
/// A JSON converter for the <see cref="LocalizedString"/> type which serializes it as a simple JSON string.
/// </summary>
/// <remarks>
/// It also reads the object form, <c>{"Value": "...", "ValueInNeutralLanguage": "..."}</c>. That is what a serializer without
/// this converter wrote. One such text made the settings of its whole plug-in unreadable, and the defaults were used instead.
/// </remarks>
public class LocalizedStringJsonConverter : JsonConverter<LocalizedString>
{
    /// <inheritdoc />
    public override LocalizedString Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Null)
        {
            return default;
        }

        if (reader.TokenType == JsonTokenType.String)
        {
            return new LocalizedString(reader.GetString());
        }

        if (reader.TokenType == JsonTokenType.StartObject)
        {
            return ReadObject(ref reader);
        }

        throw new JsonException($"A text was expected, but the token is {reader.TokenType}.");
    }

    /// <inheritdoc />
    public override void Write(Utf8JsonWriter writer, LocalizedString value, JsonSerializerOptions options)
    {
        writer.WriteStringValue(value.Value);
    }

    private static LocalizedString ReadObject(ref Utf8JsonReader reader)
    {
        string? value = null;
        var hasValue = false;
        while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
        {
            var isValue = reader.ValueTextEquals(nameof(LocalizedString.Value));
            reader.Read();
            if (isValue && reader.TokenType is (JsonTokenType.String or JsonTokenType.Null))
            {
                value = reader.GetString();
                hasValue = true;
            }
            else
            {
                reader.Skip();
            }
        }

        return hasValue ? new LocalizedString(value) : throw new JsonException("The object is no text: it has no value.");
    }
}
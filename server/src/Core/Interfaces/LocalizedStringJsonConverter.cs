// <copyright file="LocalizedStringJsonConverter.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

using System.Text.Json;
using System.Text.Json.Serialization;

/// <summary>
/// Writes a <see cref="LocalizedString"/> to JSON as one string with all translations.
/// </summary>
/// <remarks>Another token than a string throws a plain exception, as the spec of the data model says (DM-062). The spec of the interfaces wants a <c>JsonException</c>.</remarks>
public class LocalizedStringJsonConverter : JsonConverter<LocalizedString>
{
    /// <inheritdoc />
    public override LocalizedString Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        return reader.TokenType switch
        {
            JsonTokenType.Null => default,
            JsonTokenType.String => new(reader.GetString()),
            _ => throw new Exception($"Unexpected token parsing binary. Expected String, got {reader.TokenType}."),
        };
    }

    /// <inheritdoc />
    public override void Write(Utf8JsonWriter writer, LocalizedString value, JsonSerializerOptions options) => writer.WriteStringValue(value.Value);
}

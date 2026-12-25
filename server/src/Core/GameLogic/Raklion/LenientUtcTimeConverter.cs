// <copyright file="LenientUtcTimeConverter.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Raklion;

using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

/// <summary>Stores a time in UTC as ISO 8601 with fractions. What can't be read counts as no time, so that it doesn't make the other settings unusable.</summary>
public sealed class LenientUtcTimeConverter : JsonConverter<DateTime?>
{
    /// <summary>Makes the stored text of a time.</summary>
    /// <param name="time">The time in UTC.</param>
    /// <returns>The text.</returns>
    public static string ToText(DateTime time) => DateTime.SpecifyKind(time, DateTimeKind.Utc).ToString("O", CultureInfo.InvariantCulture);

    /// <inheritdoc />
    public override DateTime? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.String)
        {
            reader.Skip();
            return null;
        }

        return DateTime.TryParse(reader.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var time) ? time : null;
    }

    /// <inheritdoc />
    public override void Write(Utf8JsonWriter writer, DateTime? value, JsonSerializerOptions options)
    {
        if (value is { } time)
        {
            writer.WriteStringValue(ToText(time));
        }
        else
        {
            writer.WriteNullValue();
        }
    }
}

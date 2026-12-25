// <copyright file="UtcDateTimeJsonConverter.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework.Json;

using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

/// <summary>Reads times of the database as UTC. One without an offset is already UTC.</summary>
/// <remarks>The database stores the first and the last possible time of .NET as endless ones. Unconfirmed: that they are read back like that.</remarks>
public class UtcDateTimeJsonConverter : JsonConverter<DateTime>
{
    /// <inheritdoc />
    public override DateTime Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        => (reader.TokenType is JsonTokenType.String ? reader.GetString() : null) switch
        {
            "-infinity" => DateTime.SpecifyKind(DateTime.MinValue, DateTimeKind.Utc),
            "infinity" => DateTime.SpecifyKind(DateTime.MaxValue, DateTimeKind.Utc),
            { } text when DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var result) => result,
            _ => throw new JsonException("A time was expected."),
        };

    /// <inheritdoc />
    public override void Write(Utf8JsonWriter writer, DateTime value, JsonSerializerOptions options)
        => writer.WriteStringValue((value.Kind is DateTimeKind.Unspecified ? DateTime.SpecifyKind(value, DateTimeKind.Utc) : value.ToUniversalTime()).ToString("O", CultureInfo.InvariantCulture));
}

// <copyright file="JsonObjectDeserializer.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework.Json;

using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using HNMO.PlugIns;

/// <summary>
/// A deserializer which parses the json retrieved from the postgres database by using a query built by the <see cref="JsonQueryBuilder"/>.
/// We need to register special converters, because postgres provides binary data and intervals in non-standard formats.
/// </summary>
public class JsonObjectDeserializer : HNMO.Persistence.Json.JsonObjectDeserializer
{
    /// <inheritdoc/>
    protected override void BeforeDeserialize(JsonSerializerOptions options)
    {
        base.BeforeDeserialize(options);
        options.Converters.Add(new UtcDateTimeJsonConverter());
        options.Converters.Add(new IntervalAsTimeSpanJsonConverter());
        if (!JsonConverterRegistry.Converters.Any(converter => converter is BinaryAsHexJsonConverter))
        {
            options.Converters.Add(new BinaryAsHexJsonConverter());
        }

        foreach (var converter in JsonConverterRegistry.Converters)
        {
            options.Converters.Add(converter);
        }
    }

    private sealed class UtcDateTimeJsonConverter : JsonConverter<DateTime>
    {
        public override DateTime Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            var raw = reader.GetString();
            if (raw is not null && DateTimeOffset.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var dto))
            {
                return dto.UtcDateTime;
            }

            var value = reader.GetDateTime();
            return value.Kind == DateTimeKind.Unspecified
                ? DateTime.SpecifyKind(value, DateTimeKind.Utc)
                : value.ToUniversalTime();
        }

        public override void Write(Utf8JsonWriter writer, DateTime value, JsonSerializerOptions options)
        {
            var utc = value.Kind == DateTimeKind.Unspecified
                ? DateTime.SpecifyKind(value, DateTimeKind.Utc)
                : value.ToUniversalTime();
            writer.WriteStringValue(utc);
        }
    }
}
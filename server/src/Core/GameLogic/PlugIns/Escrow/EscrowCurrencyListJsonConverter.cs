// <copyright file="EscrowCurrencyListJsonConverter.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.Escrow;

using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

/// <summary>
/// Deserializes escrow currency lists accepting both string names and legacy 1.0.9 numeric enum values.
/// </summary>
public sealed class EscrowCurrencyListJsonConverter : JsonConverter<List<string>>
{
    private static readonly string[] NumericCurrencies =
    [
        "Zen",
        "WCoinC",
        "WCoinP",
        "GoblinPoints",
        "JewelBless",
        "JewelSoul",
        "JewelChaos",
        "JewelCreation",
        "JewelLife",
    ];

    /// <inheritdoc />
    public override bool HandleNull => true;

    /// <inheritdoc />
    public override List<string> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Null)
        {
            return [];
        }

        if (reader.TokenType == JsonTokenType.StartArray)
        {
            return ReadCurrencyArray(ref reader);
        }

        if (reader.TokenType == JsonTokenType.StartObject)
        {
            List<string>? values = null;
            while (reader.Read())
            {
                if (reader.TokenType == JsonTokenType.EndObject)
                {
                    return values ?? throw new JsonException("Expected '$values' array when parsing AllowedCurrencies object.");
                }

                if (reader.TokenType != JsonTokenType.PropertyName)
                {
                    throw new JsonException($"Unexpected token parsing AllowedCurrencies object. Got {reader.TokenType}.");
                }

                var propName = reader.GetString();
                if (!reader.Read())
                {
                    throw new JsonException("Unexpected end of AllowedCurrencies JSON object.");
                }

                if (string.Equals(propName, "$id", StringComparison.Ordinal))
                {
                    reader.Skip();
                }
                else if (string.Equals(propName, "$values", StringComparison.Ordinal))
                {
                    if (reader.TokenType != JsonTokenType.StartArray)
                    {
                        throw new JsonException($"Expected '$values' to be StartArray when parsing AllowedCurrencies. Got {reader.TokenType}.");
                    }

                    values = ReadCurrencyArray(ref reader);
                }
                else
                {
                    throw new JsonException($"Unexpected property '{propName}' when parsing AllowedCurrencies object.");
                }
            }

            throw new JsonException("Unterminated AllowedCurrencies JSON object.");
        }

        throw new JsonException($"Unexpected token parsing AllowedCurrencies. Expected StartArray or StartObject, got {reader.TokenType}.");
    }

    /// <inheritdoc />
    public override void Write(Utf8JsonWriter writer, List<string> value, JsonSerializerOptions options)
    {
        writer.WriteStartArray();
        if (value is not null)
        {
            for (var i = 0; i < value.Count; i++)
            {
                writer.WriteStringValue(value[i]);
            }
        }

        writer.WriteEndArray();
    }

    private static List<string> ReadCurrencyArray(ref Utf8JsonReader reader)
    {
        var result = new List<string>();
        while (reader.Read())
        {
            if (reader.TokenType == JsonTokenType.EndArray)
            {
                return result;
            }

            switch (reader.TokenType)
            {
                case JsonTokenType.String:
                    if (reader.GetString() is { } name && !string.IsNullOrWhiteSpace(name))
                    {
                        result.Add(name);
                    }

                    break;

                case JsonTokenType.Number:
                    var index = reader.GetInt32();
                    result.Add(index >= 0 && index < NumericCurrencies.Length
                        ? NumericCurrencies[index]
                        : index.ToString(CultureInfo.InvariantCulture));
                    break;

                default:
                    throw new JsonException($"Unexpected token inside AllowedCurrencies array. Expected String or Number, got {reader.TokenType}.");
            }
        }

        throw new JsonException("Unterminated AllowedCurrencies JSON array.");
    }
}

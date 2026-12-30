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

        if (reader.TokenType != JsonTokenType.StartArray)
        {
            throw new JsonException($"Unexpected token parsing AllowedCurrencies. Expected StartArray, got {reader.TokenType}.");
        }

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
}

// <copyright file="WorldBossRankByJsonConverter.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.WorldBosses;

using System.Text.Json;
using System.Text.Json.Serialization;

/// <summary>
/// Deserializes <see cref="WorldBossRankBy"/> from case-insensitive enum names, numeric values,
/// or the legacy 1.0.9 alias <c>"Player"</c> (mapped to <see cref="WorldBossRankBy.Character"/>).
/// </summary>
public sealed class WorldBossRankByJsonConverter : JsonConverter<WorldBossRankBy>
{
    /// <inheritdoc />
    public override WorldBossRankBy Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        return reader.TokenType switch
        {
            JsonTokenType.String => ParseString(reader.GetString()),
            JsonTokenType.Number => (WorldBossRankBy)reader.GetInt32(),
            _ => throw new JsonException($"Unexpected token parsing WorldBossRankBy. Expected String or Number, got {reader.TokenType}."),
        };
    }

    /// <inheritdoc />
    public override void Write(Utf8JsonWriter writer, WorldBossRankBy value, JsonSerializerOptions options)
        => writer.WriteStringValue(value.ToString());

    private static WorldBossRankBy ParseString(string? text)
    {
        if (string.Equals(text, "Player", StringComparison.OrdinalIgnoreCase))
        {
            return WorldBossRankBy.Character;
        }

        if (Enum.TryParse<WorldBossRankBy>(text, ignoreCase: true, out var parsed))
        {
            return parsed;
        }

        throw new JsonException($"Unknown WorldBossRankBy value '{text}'.");
    }
}

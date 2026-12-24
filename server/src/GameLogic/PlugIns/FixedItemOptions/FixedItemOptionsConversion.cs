// <copyright file="FixedItemOptionsConversion.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic.PlugIns.FixedItemOptions;

using System.Text.Json;
using System.Text.Json.Nodes;

/// <summary>
/// Converts the saved rules of version 1.0.8 and older. There, option number n was forced when the saved number and n had a
/// bit in common, so 1 gave the options 1, 3 and 5. Now option n is bit n - 1. The converted rules give the same options as before.
/// </summary>
public static class FixedItemOptionsConversion
{
    /// <summary>Gets the number which now forces the options which <paramref name="oldBits"/> forced before.</summary>
    /// <param name="oldBits">The saved number of the older version.</param>
    /// <returns>The number for this version; 0 when the old one didn't force any option.</returns>
    public static int ConvertBits(int oldBits) =>
        Enumerable.Range(1, 6).Where(number => (oldBits & number) != 0).Sum(number => 1 << (number - 1));

    /// <summary>Converts saved settings once. Everything else in them stays as it is.</summary>
    /// <param name="savedSettings">The saved settings.</param>
    /// <returns>The converted settings, or <see langword="null"/> when there is nothing to convert or they can't be read.</returns>
    public static string? Convert(string? savedSettings)
    {
        if (string.IsNullOrWhiteSpace(savedSettings))
        {
            return null;
        }

        JsonObject? root;
        try
        {
            root = JsonNode.Parse(savedSettings, new JsonNodeOptions { PropertyNameCaseInsensitive = true }) as JsonObject;
        }
        catch (JsonException)
        {
            return null;
        }

        if (root is null || (root[nameof(FixedItemOptionsConfiguration.AreExcellentBitsConverted)] as JsonValue)?.GetValueKind() == JsonValueKind.True)
        {
            return null;
        }

        // The admin panel saves lists with reference markers, as "$values".
        var rules = root[nameof(FixedItemOptionsConfiguration.Rules)];
        foreach (var rule in ((rules as JsonArray) ?? (rules as JsonObject)?["$values"] as JsonArray ?? []).OfType<JsonObject>())
        {
            if (rule[nameof(FixedItemOptionRule.ForcedExcellentBits)] is JsonValue value
                && value.TryGetValue<int>(out var before)
                && ConvertBits(before) is var after
                && after != before)
            {
                rule[nameof(FixedItemOptionRule.ForcedExcellentBits)] = after;
                rule[nameof(FixedItemOptionRule.ExcellentBitsBeforeUpdate)] = before;
            }
        }

        root[nameof(FixedItemOptionsConfiguration.AreExcellentBitsConverted)] = true;
        return root.ToJsonString();
    }
}

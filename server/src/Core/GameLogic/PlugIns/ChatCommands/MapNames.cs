// <copyright file="MapNames.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.Globalization;
using HNMO.DataModel.Configuration;
using HNMO.Interfaces;

/// <summary>Finds maps by what players call them.</summary>
/// <remarks>A name can be the one of the warp list or of the map, in the language of the player or in English. Spaces, signs and the case don't matter.</remarks>
internal static class MapNames
{
    private static readonly Dictionary<string, string> OtherSpellings = new(StringComparer.Ordinal)
    {
        ["aida"] = "aida1",
        ["elbeland"] = "elveland",
        ["elbeland2"] = "elveland2",
        ["elbeland3"] = "elveland3",
        ["elvenland"] = "elveland",
        ["elvenland2"] = "elveland2",
        ["elvenland3"] = "elveland3",
        ["kanturu"] = "kantururuins1",
        ["swamp"] = "peaceswamp",
        ["karutan"] = "karutan1",
    };

    /// <summary>Finds a map.</summary>
    /// <param name="player">Who looks for it.</param>
    /// <param name="text">Its number or a name of it.</param>
    /// <returns>The map; <c>null</c> if there is none.</returns>
    public static GameMapDefinition? FindMap(Player player, string text)
    {
        var configuration = player.GameContext.Configuration;
        return TryGetNumber(text, out var number)
            ? configuration.Maps.FirstOrDefault(x => x.Number == number)
            : Find(text, name => configuration.Maps.FirstOrDefault(x => IsNamed(player, x.Name, name)) ?? configuration.WarpList.FirstOrDefault(x => IsNamed(player, x.Name, name))?.Gate?.Map);
    }

    /// <summary>Finds an entry of the warp list.</summary>
    /// <param name="player">Who looks for it.</param>
    /// <param name="text">The name of the entry, or the number or a name of the map behind it.</param>
    /// <returns>The entry; <c>null</c> if there is none.</returns>
    public static WarpInfo? FindWarp(Player player, string text)
    {
        var warps = player.GameContext.Configuration.WarpList;
        return TryGetNumber(text, out var number)
            ? warps.FirstOrDefault(x => x.Gate?.Map?.Number == number)
            : Find(text, name => warps.FirstOrDefault(x => IsNamed(player, x.Name, name)) ?? warps.FirstOrDefault(x => x.Gate?.Map is { } map && IsNamed(player, map.Name, name)));
    }

    private static bool TryGetNumber(string text, out short number) => short.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out number);

    private static T? Find<T>(string text, Func<string, T?> find)
        where T : class
    {
        var name = Simplify(text);
        return name.Length == 0 ? null : find(name) ?? (OtherSpellings.TryGetValue(name, out var other) ? find(other) : null);
    }

    private static bool IsNamed(Player player, LocalizedString full, string name)
        => Simplify(player.GetText(() => full.ToString() ?? string.Empty)) == name || Simplify(full.ValueInNeutralLanguage) == name;

    private static string Simplify(string text) => string.Concat(text.Where(char.IsLetterOrDigit)).ToUpperInvariant().ToLowerInvariant();
}

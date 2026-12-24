// <copyright file="MapPlaceMark.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.Components.EasyForm;

using System.Globalization;
using HNMO.DataModel.Configuration;
using HNMO.Interfaces;
using HNMO.Web.Shared.Components.MapEditor;

/// <summary>Something which already stands on a map: an NPC, a gate or a place where players arrive.</summary>
/// <param name="Name">The name in the page's language.</param>
/// <param name="Place">Where it stands.</param>
/// <param name="CssClass">The look, the same as in the map editor.</param>
public sealed record MapPlaceMark(string Name, MapPlace Place, string CssClass)
{
    private static readonly MapObjectStyleService Styles = new();

    /// <summary>Gets everything which stands on a map, without its monsters and traps.</summary>
    /// <param name="map">The map.</param>
    /// <returns>The marks, sorted by name.</returns>
    public static List<MapPlaceMark> GetAll(GameMapDefinition map)
    {
        var npcs = (map.MonsterSpawns ?? [])
            .Where(spawn => spawn.MonsterDefinition is { ObjectKind: not (NpcObjectKind.Monster or NpcObjectKind.Trap) })
            .Select(spawn => new MapPlaceMark(Text(spawn.MonsterDefinition!.Designation), new MapPlace(spawn.X1, spawn.Y1, spawn.X2, spawn.Y2).Sorted, Styles.GetCssClass(spawn, null)));
        var gates = (map.EnterGates ?? [])
            .Select(gate => new MapPlaceMark(
                gate.TargetGate?.Map is { } target ? string.Format(L("Gate to {0}", "Cổng đến {0}"), Text(target.Name)) : L("Gate", "Cổng"),
                new MapPlace(gate.X1, gate.Y1, gate.X2, gate.Y2).Sorted,
                Styles.GetCssClass(gate, null)));
        var arrivals = (map.ExitGates ?? [])
            .Select(gate => new MapPlaceMark(L("Players arrive here", "Nơi người chơi đến"), new MapPlace(gate.X1, gate.Y1, gate.X2, gate.Y2).Sorted, Styles.GetCssClass(gate, null)));
        return npcs.Concat(gates).Concat(arrivals)
            .OrderBy(mark => mark.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    /// <summary>Gets a name in the page's language.</summary>
    /// <param name="name">The name in all languages.</param>
    /// <returns>The name.</returns>
    public static string Text(LocalizedString name) =>
        name.GetTranslation(CultureInfo.CurrentUICulture) is { Length: > 0 } text ? text : name.ValueInNeutralLanguage ?? string.Empty;

    private static string L(string en, string vi) => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "vi" ? vi : en;
}

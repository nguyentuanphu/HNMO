// <copyright file="PentagramStateWriter.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.SeasonNineSystems;

using System.Text;
using System.Text.Json;
using HNMO.DataModel.Entities;

/// <summary>Writes the pentagram state the web client shows (HnmoPentagramState, <c>F5 5C</c>), as plain-ASCII JSON.</summary>
public static class PentagramStateWriter
{
    /// <summary>The state when the system is off or this isn't a Season 9 realm.</summary>
    public const string DisabledState = "{\"v\":1,\"enabled\":false,\"worn\":null,\"items\":[]}";

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = false };

    /// <summary>Writes the state of a player.</summary>
    /// <param name="player">The player.</param>
    /// <param name="result">The result of the last action, or <c>null</c>.</param>
    /// <param name="openWindow">Whether the web client should open the window (an NPC asked for it).</param>
    /// <returns>The JSON.</returns>
    public static string Write(Player player, PentagramActionResult? result = null, bool openWindow = false)
    {
        if (PentagramActions.Configuration(player) is not { } configuration)
        {
            return DisabledState;
        }

        object? Errtel(ErrtelInfo? info) => info is null
            ? null
            : new
            {
                number = info.Number,
                element = (byte)info.Element,
                options = info.Options.Select(o => new
                {
                    index = o.Index,
                    level = o.Level,
                    value = Pentagram.OptionValue(configuration, o.Index, o.Level),
                    name = PentagramData.Option(configuration, o.Index)?.Name ?? string.Empty,
                }).ToList(),
            };

        var worn = Pentagram.Worn(player);
        var items = new List<object>();
        var bagErrtels = (player.Inventory?.Items ?? []).Where(i => Pentagram.IsErrtel(i.Definition)).OrderBy(i => i.ItemSlot).ToList();
        foreach (var item in player.Inventory?.Items ?? [])
        {
            if (Pentagram.IsPentagram(item.Definition))
            {
                items.Add(new { slot = item.ItemSlot, number = item.Definition!.Number, element = item.PentagramElement, errtels = Pentagram.ReadSlots(item).Select(Errtel).ToList(), usable = Pentagram.UsableSlots(configuration, item.Definition) });
            }
            else if (Pentagram.IsErrtel(item.Definition))
            {
                var info = Pentagram.ReadErrtel(item);
                items.Add(new
                {
                    slot = item.ItemSlot,
                    number = item.Definition!.Number,
                    element = item.PentagramElement,
                    errtel = Errtel(info),
                    levelUp = LevelUp(configuration, item, info),
                    rankUp = RankUp(configuration, item, info, bagErrtels),
                });
            }
        }

        var payload = new
        {
            v = 1,
            enabled = true,

            // 1: the mix and extraction terms (levelUp, rankUp, worn.extract) are in this state.
            details = 1,
            worn = worn is null
                ? null
                : new
                {
                    number = worn.Definition!.Number,
                    element = worn.PentagramElement,
                    usable = Pentagram.UsableSlots(configuration, worn.Definition),
                    errtels = Pentagram.ReadSlots(worn).Select(Errtel).ToList(),
                    extract = Pentagram.ReadSlots(worn)
                        .Select((info, slot) => (info, slot))
                        .Where(e => e.info is not null)
                        .Select(e => Terms(PentagramData.ExtractTerms(configuration, e.slot, e.info!), ("slot", e.slot)))
                        .ToList(),
                },
            items,
            costs = new
            {
                levelUpZenPerLevel = configuration.ErrtelLevelUpZenPerLevel,
                rankUpZen = configuration.ErrtelRankUpZen,
                extractZen = configuration.ErrtelExtractZen,
                mixNpc = configuration.PentagramMixNpcNumber,
            },
            result = result?.ToString(),
            open = openWindow,
        };

        return EscapeNonAscii(JsonSerializer.Serialize(payload, JsonOptions));
    }

    private static Dictionary<string, object>? LevelUp(SeasonNineSystemsConfiguration configuration, Item item, ErrtelInfo info)
    {
        if (PentagramData.LevelUpTerms(configuration, (byte)item.ItemSlot, info) is not { } terms)
        {
            return null;
        }

        return Terms(terms, ("toLevel", info.Options.Min(o => o.Level) + 1));
    }

    // The partner is the errtel a rank-up would use up: the first other one in the bag (lowest slot) of the same kind,
    // element and rank, which is what the window sends and the server re-checks.
    private static Dictionary<string, object>? RankUp(SeasonNineSystemsConfiguration configuration, Item item, ErrtelInfo info, List<Item> bagErrtels)
    {
        var partner = bagErrtels.FirstOrDefault(o => o != item && o.Definition == item.Definition
            && Pentagram.ReadErrtel(o) is { } other && other.Element == info.Element && other.Options.Count == info.Options.Count);
        if (partner is null || PentagramData.RankUpTerms(configuration, (byte)item.ItemSlot, info, (byte)partner.ItemSlot, Pentagram.ReadErrtel(partner)) is not { } terms)
        {
            return null;
        }

        return Terms(terms, ("toRank", info.Options.Count + 1), ("partnerSlot", partner.ItemSlot), ("partnerOptions", Pentagram.ReadErrtel(partner).Options.Select(o => new { index = o.Index, level = o.Level }).ToList()));
    }

    private static Dictionary<string, object> Terms(PentagramTerms terms, params (string Key, object Value)[] extra)
    {
        var entry = new Dictionary<string, object> { ["zen"] = terms.Zen, ["successRate"] = terms.SuccessRate, ["terms"] = terms.Token };
        foreach (var (key, value) in extra)
        {
            entry[key] = value;
        }

        return entry;
    }

    private static string EscapeNonAscii(string json)
    {
        var sb = new StringBuilder(json.Length);
        foreach (var c in json)
        {
            if (c <= 0x7F)
            {
                sb.Append(c);
            }
            else
            {
                sb.Append("\\u").Append(((int)c).ToString("x4"));
            }
        }

        return sb.ToString();
    }
}
